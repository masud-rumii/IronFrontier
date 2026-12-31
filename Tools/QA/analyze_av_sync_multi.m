// IronFrontier IF-014 CP3R — Multi-shot in-file AV sync analyzer.
// Decodes ALL audio PCM + H.264 video frames directly from a recorded .mov container.
// Finds up to 6 distinct firing transients separated by >= 2.0 s, locates each shot's exact
// rendered muzzle-flash frame, reports frame-resolution uncertainty, and saves pre/flash PNGs.
//
// Build:
//   clang -fobjc-arc -O2 -framework AVFoundation -framework CoreMedia -framework CoreGraphics \
//         -framework CoreVideo -framework AppKit -framework Foundation \
//         Tools/QA/analyze_av_sync_multi.m -o Tools/QA/analyze_av_sync_multi

#import <Foundation/Foundation.h>
#import <AVFoundation/AVFoundation.h>
#import <CoreMedia/CoreMedia.h>
#import <CoreGraphics/CoreGraphics.h>
#import <AppKit/AppKit.h>
#import <math.h>

static void saveCGImagePNG(CGImageRef img, NSString *path) {
    NSBitmapImageRep *rep = [[NSBitmapImageRep alloc] initWithCGImage:img];
    NSData *png = [rep representationUsingType:NSBitmapImageFileTypePNG properties:@{}];
    [png writeToFile:path atomically:YES];
}

int main(int argc, const char *argv[]) {
    @autoreleasepool {
        if (argc < 3) {
            fprintf(stderr, "Usage: analyze_av_sync_multi <input.mov> <out_dir>\n");
            return 2;
        }
        NSString *movPath = [NSString stringWithUTF8String:argv[1]];
        NSString *outDir = [NSString stringWithUTF8String:argv[2]];
        [[NSFileManager defaultManager] createDirectoryAtPath:outDir withIntermediateDirectories:YES attributes:nil error:nil];

        AVURLAsset *asset = [AVURLAsset URLAssetWithURL:[NSURL fileURLWithPath:movPath] options:nil];
        NSArray<AVAssetTrack *> *aTracks = [asset tracksWithMediaType:AVMediaTypeAudio];
        NSArray<AVAssetTrack *> *vTracks = [asset tracksWithMediaType:AVMediaTypeVideo];
        if (aTracks.count == 0 || vTracks.count == 0) {
            fprintf(stderr, "ERROR: Missing audio (%lu) or video (%lu) track.\n", (unsigned long)aTracks.count, (unsigned long)vTracks.count);
            return 3;
        }
        double nominalFps = vTracks.firstObject.nominalFrameRate;
        if (nominalFps < 1.0) nominalFps = 30.0;
        double frameStepSec = 1.0 / nominalFps;
        double halfFrameMs = (frameStepSec * 0.5) * 1000.0;

        // Decode entire AAC track to interleaved float32 PCM.
        NSError *err = nil;
        AVAssetReader *aReader = [AVAssetReader assetReaderWithAsset:asset error:&err];
        NSDictionary *aOutSet = @{
            AVFormatIDKey: @(kAudioFormatLinearPCM),
            AVLinearPCMIsFloatKey: @YES,
            AVLinearPCMBitDepthKey: @32,
            AVLinearPCMIsNonInterleaved: @NO,
            AVLinearPCMIsBigEndianKey: @NO
        };
        AVAssetReaderTrackOutput *aOut = [AVAssetReaderTrackOutput assetReaderTrackOutputWithTrack:aTracks.firstObject outputSettings:aOutSet];
        [aReader addOutput:aOut];
        if (![aReader startReading]) {
            fprintf(stderr, "ERROR: Audio reader failed: %s\n", aReader.error.localizedDescription.UTF8String);
            return 4;
        }

        double sampleRate = 48000.0;
        int channels = 2;
        NSMutableData *pcmData = [NSMutableData dataWithCapacity:48000 * 2 * 4 * 80];
        while (aReader.status == AVAssetReaderStatusReading) {
            CMSampleBufferRef sb = [aOut copyNextSampleBuffer];
            if (!sb) break;
            CMBlockBufferRef bb = CMSampleBufferGetDataBuffer(sb);
            size_t len = 0;
            char *ptr = NULL;
            if (bb && CMBlockBufferGetDataPointer(bb, 0, NULL, &len, &ptr) == kCMBlockBufferNoErr && len > 0) {
                [pcmData appendBytes:ptr length:len];
            }
            CFRelease(sb);
        }

        const float *samples = (const float *)pcmData.bytes;
        NSInteger totalFloats = pcmData.length / sizeof(float);
        NSInteger totalFrames = totalFloats / channels;
        double totalDurSec = (double)totalFrames / sampleRate;

        float globalPeak = 0.0f;
        double sumSq = 0.0;
        int clipped = 0;
        for (NSInteger i = 0; i < totalFloats; i++) {
            float a = fabsf(samples[i]);
            if (a > globalPeak) globalPeak = a;
            if (a >= 0.9995f) clipped++;
            sumSq += (double)samples[i] * samples[i];
        }
        double peakDb = globalPeak > 1e-6f ? 20.0 * log10(globalPeak) : -120.0;
        double rmsDb = sqrt(sumSq / MAX(1L, totalFloats)) > 1e-6 ? 20.0 * log10(sqrt(sumSq / MAX(1L, totalFloats))) : -120.0;

        // 10 ms bin peak envelope across full recording.
        NSInteger win = (NSInteger)(sampleRate * 0.010);
        NSInteger numBins = totalFrames / win;
        float *binPeak = (float *)calloc(numBins, sizeof(float));
        float *binJump = (float *)calloc(numBins, sizeof(float));
        for (NSInteger b = 0; b < numBins; b++) {
            float p = 0.0f;
            for (NSInteger f = b * win; f < (b + 1) * win; f++) {
                float a = fmaxf(fabsf(samples[f * channels]), fabsf(samples[f * channels + 1]));
                if (a > p) p = a;
            }
            binPeak[b] = p;
        }
        for (NSInteger b = 30; b < numBins; b++) {
            float prev = 0.0f;
            for (NSInteger k = b - 25; k < b - 2; k++) {
                if (binPeak[k] > prev) prev = binPeak[k];
            }
            binJump[b] = binPeak[b] - prev;
        }

        // Greedy non-maximum suppression for strongest firing transients (>= 2.5 s apart, starting after 5 s).
        typedef struct { NSInteger bin; float peak; float jump; } PeakEvent;
        PeakEvent events[6];
        int evCount = 0;
        NSInteger minSep = (NSInteger)(2.5 / 0.010);
        float minPeak = fmaxf(0.18f, globalPeak * 0.35f);
        BOOL used[32000] = {0};

        for (int iter = 0; iter < 6; iter++) {
            NSInteger bestB = -1;
            float bestScore = 0.0f;
            for (NSInteger b = (NSInteger)(5.0 / 0.010); b < numBins - 5; b++) {
                if (used[b < 32000 ? b : 31999]) continue;
                if (binPeak[b] < minPeak || binJump[b] < 0.08f) continue;
                float score = binJump[b] * 0.6f + binPeak[b] * 0.4f;
                if (score > bestScore) { bestScore = score; bestB = b; }
            }
            if (bestB < 0) break;
            events[evCount].bin = bestB;
            events[evCount].peak = binPeak[bestB];
            events[evCount].jump = binJump[bestB];
            evCount++;
            for (NSInteger k = MAX(0L, bestB - minSep); k <= MIN(numBins - 1, bestB + minSep); k++) {
                if (k < 32000) used[k] = YES;
            }
        }
        // Sort chronologically
        for (int i = 0; i < evCount; i++) {
            for (int j = i + 1; j < evCount; j++) {
                if (events[j].bin < events[i].bin) {
                    PeakEvent tmp = events[i]; events[i] = events[j]; events[j] = tmp;
                }
            }
        }

        AVAssetImageGenerator *gen = [AVAssetImageGenerator assetImageGeneratorWithAsset:asset];
        gen.appliesPreferredTrackTransform = YES;
        gen.requestedTimeToleranceBefore = kCMTimeZero;
        gen.requestedTimeToleranceAfter = kCMTimeZero;

        printf("{\n");
        printf("  \"movPath\": \"%s\",\n", movPath.UTF8String);
        printf("  \"videoNominalFps\": %.2f,\n", nominalFps);
        printf("  \"frameResolutionMs\": %.2f,\n", frameStepSec * 1000.0);
        printf("  \"halfFrameUncertaintyMs\": %.2f,\n", halfFrameMs);
        printf("  \"audioDurationSec\": %.4f,\n", totalDurSec);
        printf("  \"audioPeakDbfs\": %.2f,\n", peakDb);
        printf("  \"audioRmsDbfs\": %.2f,\n", rmsDb);
        printf("  \"audioClippedSamples\": %d,\n", clipped);
        printf("  \"detectedEvents\": %d,\n", evCount);
        printf("  \"events\": [\n");

        for (int i = 0; i < evCount; i++) {
            NSInteger peakBin = events[i].bin;
            // Refine exact PCM onset relative to pre-shot baseline [-0.6s .. -0.2s].
            NSInteger f0 = MAX(0L, (peakBin - 60) * win);
            NSInteger f1 = MAX(0L, (peakBin - 20) * win);
            double preSq = 0.0; long preN = 0;
            for (NSInteger f = f0; f < f1; f++) {
                float a = fmaxf(fabsf(samples[f * channels]), fabsf(samples[f * channels + 1]));
                preSq += (double)a * a; preN++;
            }
            float floorRms = preN > 0 ? sqrtf((float)(preSq / preN)) : 0.01f;
            float thresh = fmaxf(floorRms * 4.0f, events[i].peak * 0.22f);
            NSInteger scanA = MAX(0L, (peakBin - 35) * win);
            NSInteger scanB = MIN(totalFrames, (peakBin + 2) * win);
            NSInteger onsetSample = scanA;
            for (NSInteger f = scanA; f < scanB; f++) {
                float a = fmaxf(fabsf(samples[f * channels]), fabsf(samples[f * channels + 1]));
                if (a >= thresh) { onsetSample = f; break; }
            }
            double audioOnsetSec = (double)onsetSample / sampleRate;
            double peakSec = (double)(peakBin * win) / sampleRate;

            // Scan H.264 frames [onset - 0.30s .. onset + 0.30s] at exact 30fps step for muzzle flash!
            double tStart = MAX(0.0, audioOnsetSec - 0.30);
            double tEnd = MIN(CMTimeGetSeconds(asset.duration), audioOnsetSec + 0.30);
            double prevWarm = -1.0;
            double bestFlashSec = -1.0;
            double bestWarmDelta = -999.0;
            CGImageRef preCG = NULL;
            CGImageRef bestCG = NULL;
            for (double t = tStart; t <= tEnd; t += frameStepSec) {
                CMTime actual = kCMTimeZero;
                CGImageRef cg = [gen copyCGImageAtTime:CMTimeMakeWithSeconds(t, 600) actualTime:&actual error:nil];
                if (!cg) continue;
                double aSec = CMTimeGetSeconds(actual);
                size_t w = CGImageGetWidth(cg), h = CGImageGetHeight(cg);
                NSBitmapImageRep *rep = [[NSBitmapImageRep alloc] initWithCGImage:cg];
                NSInteger x0 = w * 30 / 100, x1 = w * 70 / 100;
                NSInteger y0 = h * 30 / 100, y1 = h * 76 / 100;
                double warmSum = 0.0; long cnt = 0;
                for (NSInteger y = y0; y < y1; y += 3) {
                    for (NSInteger x = x0; x < x1; x += 3) {
                        NSColor *c = [rep colorAtX:x y:y];
                        double r = c.redComponent, g = c.greenComponent, b = c.blueComponent;
                        warmSum += (r + 0.75 * g - 0.45 * b);
                        cnt++;
                    }
                }
                double warmAvg = cnt > 0 ? warmSum / cnt : 0.0;
                if (prevWarm >= 0.0) {
                    double d = warmAvg - prevWarm;
                    if (d > bestWarmDelta) {
                        bestWarmDelta = d;
                        bestFlashSec = aSec;
                        if (bestCG) CGImageRelease(bestCG);
                        bestCG = CGImageRetain(cg);
                    }
                }
                if (!preCG && aSec >= audioOnsetSec - 0.14) {
                    preCG = CGImageRetain(cg);
                }
                prevWarm = warmAvg;
                CGImageRelease(cg);
            }
            if (preCG) {
                saveCGImagePNG(preCG, [NSString stringWithFormat:@"%@/shot_%d_prefire.png", outDir, i + 1]);
                CGImageRelease(preCG);
            }
            if (bestCG) {
                saveCGImagePNG(bestCG, [NSString stringWithFormat:@"%@/shot_%d_flash_t%.3f.png", outDir, i + 1, bestFlashSec]);
                CGImageRelease(bestCG);
            }
            double deltaMs = (bestFlashSec >= 0.0) ? (audioOnsetSec - bestFlashSec) * 1000.0 : 9999.0;
            printf("    {\"index\": %d, \"peakSec\": %.4f, \"audioOnsetSec\": %.4f, \"audioPeakLin\": %.4f, \"bestFlashFrameSec\": %.4f, \"warmDelta\": %.5f, \"audioMinusVisualMs\": %.2f, \"uncertaintyMs\": %.2f}%s\n",
                   i + 1, peakSec, audioOnsetSec, events[i].peak, bestFlashSec, bestWarmDelta, deltaMs, halfFrameMs,
                   (i + 1 < evCount) ? "," : "");
        }
        printf("  ]\n}\n");
        free(binPeak);
        free(binJump);
    }
    return 0;
}
