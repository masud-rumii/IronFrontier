// IronFrontier IF-014 (AV-014-03) — Exact rendered-frame vs captured-audio firing sync analyzer.
// Reads decoded PCM audio and decoded H.264 frames directly from a recorded .mov using AVFoundation.
// Finds the exact rendered muzzle-flash frame timestamp and the exact audible firing-transient
// timestamp inside the SAME container file — zero reliance on scheduled log timestamps alone.
//
// Build:
//   clang -fobjc-arc -O2 -framework AVFoundation -framework CoreMedia -framework CoreGraphics \
//         -framework CoreVideo -framework AppKit -framework Foundation Tools/QA/analyze_av_sync.m -o /tmp/analyze_av_sync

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
            fprintf(stderr, "Usage: analyze_av_sync <input.mov> <out_dir>\n");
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

        // 1. Decode entire audio track into float32 interleaved PCM and find strongest transient jump in [4s .. end].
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
        NSMutableData *pcmData = [NSMutableData dataWithCapacity:48000 * 2 * 4 * 15];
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

        // Compute 5 ms RMS envelope and locate the single sharpest peak rise (firing shot!) after t=5.0s.
        NSInteger win = (NSInteger)(sampleRate * 0.005); // 5 ms
        NSInteger numBins = totalFrames / win;
        double bestJump = -1.0;
        NSInteger bestPeakBin = -1;
        float maxBinPeak = 0.0f;
        NSInteger searchStart = (NSInteger)(5.0 / 0.005);
        for (NSInteger b = searchStart; b < numBins; b++) {
            float bPeak = 0.0f;
            for (NSInteger f = b * win; f < (b + 1) * win; f++) {
                float a = fmaxf(fabsf(samples[f * channels]), fabsf(samples[f * channels + 1]));
                if (a > bPeak) bPeak = a;
            }
            if (bPeak > maxBinPeak) { maxBinPeak = bPeak; bestPeakBin = b; }
            float prevPeak = 0.0f;
            NSInteger p0 = MAX(0L, b - 10);
            for (NSInteger f = p0 * win; f < b * win; f++) {
                float a = fmaxf(fabsf(samples[f * channels]), fabsf(samples[f * channels + 1]));
                if (a > prevPeak) prevPeak = a;
            }
            double jump = bPeak - prevPeak;
            if (bPeak > 0.05f && jump > bestJump) { bestJump = jump; }
        }
        // Compute pre-shot RMS baseline [bestPeakBin-120 .. bestPeakBin-40] and walk backwards/forwards to exact onset.
        NSInteger onsetSample = -1;
        if (bestPeakBin > 0 && maxBinPeak > 0.03f) {
            NSInteger floorStart = MAX(0L, (bestPeakBin - 120) * win);
            NSInteger floorEnd = MAX(0L, (bestPeakBin - 40) * win);
            double preSumSq = 0.0;
            long preN = 0;
            for (NSInteger f = floorStart; f < floorEnd; f++) {
                float a = fmaxf(fabsf(samples[f * channels]), fabsf(samples[f * channels + 1]));
                preSumSq += (double)a * a;
                preN++;
            }
            float floorRms = preN > 0 ? sqrtf((float)(preSumSq / preN)) : 0.01f;
            float thresh = fmaxf(floorRms * 4.0f, maxBinPeak * 0.22f);
            NSInteger scanStart = MAX(0L, (bestPeakBin - 50) * win);
            NSInteger scanEnd = MIN(totalFrames, (bestPeakBin + 1) * win);
            for (NSInteger f = scanStart; f < scanEnd; f++) {
                float a = fmaxf(fabsf(samples[f * channels]), fabsf(samples[f * channels + 1]));
                if (a >= thresh) { onsetSample = f; break; }
            }
            fprintf(stderr, "DEBUG floorRms=%.4f thresh=%.4f maxBinPeak=%.4f bestPeakSec=%.4f onsetSec=%.4f\n",
                    floorRms, thresh, maxBinPeak, (double)(bestPeakBin * win) / sampleRate,
                    onsetSample >= 0 ? (double)onsetSample / sampleRate : -1.0);
        }
        double audioOnsetSec = onsetSample >= 0 ? (double)onsetSample / sampleRate : -1.0;
        double audioPeakSec = bestPeakBin >= 0 ? (double)(bestPeakBin * win) / sampleRate : -1.0;

        // 2. Decode video frames across window [audioOnsetSec - 0.35s, audioOnsetSec + 0.35s] to find exact visual muzzle-flash/recoil frame!
        AVAssetImageGenerator *gen = [AVAssetImageGenerator assetImageGeneratorWithAsset:asset];
        gen.appliesPreferredTrackTransform = YES;
        gen.requestedTimeToleranceBefore = kCMTimeZero;
        gen.requestedTimeToleranceAfter = kCMTimeZero;

        double bestFlashSec = -1.0;
        double bestWarmDelta = -999.0;
        if (audioOnsetSec > 0.4) {
            double tStart = MAX(0.0, audioOnsetSec - 0.35);
            double tEnd = MIN(CMTimeGetSeconds(asset.duration), audioOnsetSec + 0.35);
            double prevWarm = -1.0;
            int idx = 0;
            for (double t = tStart; t <= tEnd; t += 1.0 / 30.0) {
                CMTime actual = kCMTimeZero;
                CGImageRef cg = [gen copyCGImageAtTime:CMTimeMakeWithSeconds(t, 600) actualTime:&actual error:nil];
                if (!cg) continue;
                double actualSec = CMTimeGetSeconds(actual);
                // Sample center lower-half region (where turret roof/muzzle flash sits!)
                size_t w = CGImageGetWidth(cg), h = CGImageGetHeight(cg);
                NSBitmapImageRep *rep = [[NSBitmapImageRep alloc] initWithCGImage:cg];
                NSInteger x0 = w * 35 / 100, x1 = w * 65 / 100;
                NSInteger y0 = h * 40 / 100, y1 = h * 75 / 100;
                double warmSum = 0.0;
                long cnt = 0;
                for (NSInteger y = y0; y < y1; y += 2) {
                    for (NSInteger x = x0; x < x1; x += 2) {
                        NSColor *c = [rep colorAtX:x y:y];
                        double r = c.redComponent, g = c.greenComponent, b = c.blueComponent;
                        // Muzzle flash is bright warm yellow-orange (R,G high relative to B)
                        warmSum += (r + 0.8 * g - 0.4 * b);
                        cnt++;
                    }
                }
                double warmAvg = cnt > 0 ? warmSum / cnt : 0.0;
                if (prevWarm >= 0.0) {
                    double d = warmAvg - prevWarm;
                    if (d > bestWarmDelta) {
                        bestWarmDelta = d;
                        bestFlashSec = actualSec;
                    }
                }
                // Save key comparison frames for direct visual inspection
                if (fabs(actualSec - audioOnsetSec) < 0.09 || idx == 0) {
                    NSString *fn = [NSString stringWithFormat:@"%@/frame_%02d_t%.3fs.png", outDir, idx, actualSec];
                    saveCGImagePNG(cg, fn);
                }
                prevWarm = warmAvg;
                idx++;
                CGImageRelease(cg);
            }
        }

        double avDeltaMs = (audioOnsetSec >= 0 && bestFlashSec >= 0) ? (audioOnsetSec - bestFlashSec) * 1000.0 : 9999.0;
        printf("{\n"
               "  \"movPath\": \"%s\",\n"
               "  \"audioTotalFrames\": %ld,\n"
               "  \"audioDurationSec\": %.4f,\n"
               "  \"audioPeakDbfs\": %.2f,\n"
               "  \"audioRmsDbfs\": %.2f,\n"
               "  \"audioClippedSamples\": %d,\n"
               "  \"firingPeakPeakLin\": %.4f,\n"
               "  \"firingPeakSec\": %.4f,\n"
               "  \"capturedAudioOnsetSec\": %.4f,\n"
               "  \"bestVisualFlashFrameSec\": %.4f,\n"
               "  \"bestWarmDelta\": %.5f,\n"
               "  \"audioMinusVisualOnsetMs\": %.2f\n"
               "}\n",
               movPath.UTF8String, (long)totalFrames, (double)totalFrames / sampleRate,
               peakDb, rmsDb, clipped, maxBinPeak, audioPeakSec, audioOnsetSec,
               bestFlashSec, bestWarmDelta, avDeltaMs);
    }
    return 0;
}
