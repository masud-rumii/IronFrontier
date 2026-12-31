// IronFrontier IF-014 (AV-014-02) — Native macOS ScreenCaptureKit + AVAssetWriter AV recorder.
// Uses Objective-C/clang so it compiles cleanly on macOS CommandLineTools without Swift SDK mismatches
// and without installing any third-party software. Requires macOS Screen Recording permission.
// Never bypasses OS permissions.
//
// Build:
//   clang -fobjc-arc -O2 -framework ScreenCaptureKit -framework AVFoundation \
//         -framework CoreMedia -framework CoreGraphics -framework CoreVideo -framework Foundation \
//         Tools/QA/sck_recorder.m -o Tools/QA/sck_recorder
//
// Usage:
//   ./Tools/QA/sck_recorder -pid <targetPid> -duration <seconds> -out <output.mov> [-stats <stats.json>]

#import <Foundation/Foundation.h>
#import <AppKit/AppKit.h>
#import <ScreenCaptureKit/ScreenCaptureKit.h>
#import <AVFoundation/AVFoundation.h>
#import <CoreMedia/CoreMedia.h>
#import <CoreGraphics/CoreGraphics.h>
#import <CoreVideo/CoreVideo.h>

@interface IFScreenRecorder : NSObject <SCStreamOutput, SCStreamDelegate>
@property (nonatomic, strong) AVAssetWriter *writer;
@property (nonatomic, strong) AVAssetWriterInput *videoInput;
@property (nonatomic, strong) AVAssetWriterInput *audioInput;
@property (nonatomic, strong) dispatch_queue_t sampleQueue;
@property (nonatomic, assign) BOOL startedSession;
@property (nonatomic, assign) BOOL finished;
@property (nonatomic, assign) CMTime firstVideoPTS;
@property (nonatomic, assign) CMTime lastVideoPTS;
@property (nonatomic, assign) CMTime firstAudioPTS;
@property (nonatomic, assign) CMTime lastAudioPTS;
@property (nonatomic, assign) NSInteger videoFrames;
@property (nonatomic, assign) NSInteger audioBuffers;
@property (nonatomic, strong) NSError *streamError;
@end

@implementation IFScreenRecorder

- (instancetype)init {
    self = [super init];
    if (self) {
        _sampleQueue = dispatch_queue_create("com.ironfrontier.sck.samples", DISPATCH_QUEUE_SERIAL);
        _firstVideoPTS = kCMTimeInvalid;
        _lastVideoPTS = kCMTimeInvalid;
        _firstAudioPTS = kCMTimeInvalid;
        _lastAudioPTS = kCMTimeInvalid;
    }
    return self;
}

- (void)stream:(SCStream *)stream didOutputSampleBuffer:(CMSampleBufferRef)sampleBuffer ofType:(SCStreamOutputType)type {
    if (self.finished || !CMSampleBufferDataIsReady(sampleBuffer)) return;
    CMTime pts = CMSampleBufferGetPresentationTimeStamp(sampleBuffer);

    if (type == SCStreamOutputTypeScreen) {
        CFArrayRef attachments = CMSampleBufferGetSampleAttachmentsArray(sampleBuffer, NO);
        if (attachments && CFArrayGetCount(attachments) > 0) {
            CFDictionaryRef dict = (CFDictionaryRef)CFArrayGetValueAtIndex(attachments, 0);
            NSNumber *status = (__bridge NSNumber *)CFDictionaryGetValue(dict, SCStreamFrameInfoStatus);
            if (status && status.integerValue != SCFrameStatusComplete) return;
        }

        if (!self.startedSession) {
            if (self.writer.status == AVAssetWriterStatusUnknown) {
                if (![self.writer startWriting]) return;
                [self.writer startSessionAtSourceTime:pts];
                self.startedSession = YES;
            }
        }
        if (self.videoInput.isReadyForMoreMediaData && self.writer.status == AVAssetWriterStatusWriting) {
            if ([self.videoInput appendSampleBuffer:sampleBuffer]) {
                if (!CMTIME_IS_VALID(self.firstVideoPTS)) self.firstVideoPTS = pts;
                self.lastVideoPTS = pts;
                self.videoFrames++;
            }
        }
    } else if (type == SCStreamOutputTypeAudio) {
        if (!self.startedSession || self.writer.status != AVAssetWriterStatusWriting) return;
        if (self.audioInput.isReadyForMoreMediaData) {
            if ([self.audioInput appendSampleBuffer:sampleBuffer]) {
                if (!CMTIME_IS_VALID(self.firstAudioPTS)) self.firstAudioPTS = pts;
                self.lastAudioPTS = pts;
                self.audioBuffers++;
            }
        }
    }
}

- (void)stream:(SCStream *)stream didStopWithError:(NSError *)error {
    if (error) {
        self.streamError = error;
        fprintf(stderr, "[sck_recorder] SCStream stopped with error: %s\n", error.localizedDescription.UTF8String);
    }
}

@end

int main(int argc, const char *argv[]) {
    @autoreleasepool {
        // Initialize CoreGraphics/WindowServer connection for headless CLI usage.
        [NSApplication sharedApplication];
        pid_t targetPid = 0;
        double durationSec = 5.0;
        NSString *outPath = nil;
        NSString *statsPath = nil;
        BOOL checkOnly = NO;

        for (int i = 1; i < argc; i++) {
            NSString *arg = [NSString stringWithUTF8String:argv[i]];
            if ([arg isEqualToString:@"-pid"] && i + 1 < argc) targetPid = (pid_t)atoi(argv[++i]);
            else if ([arg isEqualToString:@"-duration"] && i + 1 < argc) durationSec = atof(argv[++i]);
            else if ([arg isEqualToString:@"-out"] && i + 1 < argc) outPath = [NSString stringWithUTF8String:argv[++i]];
            else if ([arg isEqualToString:@"-stats"] && i + 1 < argc) statsPath = [NSString stringWithUTF8String:argv[++i]];
            else if ([arg isEqualToString:@"-check"]) checkOnly = YES;
        }

        if (!CGPreflightScreenCaptureAccess()) {
            fprintf(stderr, "[sck_recorder] BLOCKED: Screen Recording permission not granted. Enable in System Settings -> Privacy & Security -> Screen Recording.\n");
            return 3;
        }
        if (checkOnly) {
            printf("{\"permissionGranted\":true,\"toolchain\":\"clang-objc-ScreenCaptureKit\"}\n");
            return 0;
        }
        if (!outPath || durationSec <= 0.2) {
            fprintf(stderr, "Usage: sck_recorder -out <file.mov> -duration <sec> [-pid <pid>] [-stats <stats.json>]\n");
            return 2;
        }

        [[NSFileManager defaultManager] removeItemAtPath:outPath error:nil];

        __block SCShareableContent *content = nil;
        __block NSError *contentErr = nil;
        dispatch_semaphore_t sem = dispatch_semaphore_create(0);
        [SCShareableContent getShareableContentExcludingDesktopWindows:NO onScreenWindowsOnly:YES completionHandler:^(SCShareableContent *c, NSError *e) {
            content = c; contentErr = e;
            dispatch_semaphore_signal(sem);
        }];
        dispatch_semaphore_wait(sem, dispatch_time(DISPATCH_TIME_NOW, 10 * NSEC_PER_SEC));
        if (!content || contentErr) {
            fprintf(stderr, "[sck_recorder] Failed to query SCShareableContent: %s\n", contentErr ? contentErr.localizedDescription.UTF8String : "timeout");
            return 4;
        }

        SCContentFilter *filter = nil;
        NSInteger width = 1280, height = 720;
        if (targetPid > 0) {
            SCWindow *bestWin = nil;
            CGFloat bestArea = 0;
            for (SCWindow *w in content.windows) {
                if (w.owningApplication && w.owningApplication.processID == targetPid) {
                    CGFloat area = w.frame.size.width * w.frame.size.height;
                    if (area > bestArea) { bestArea = area; bestWin = w; }
                }
            }
            if (bestWin) {
                filter = [[SCContentFilter alloc] initWithDesktopIndependentWindow:bestWin];
                width = MAX(320, ((NSInteger)bestWin.frame.size.width) & ~1);
                height = MAX(240, ((NSInteger)bestWin.frame.size.height) & ~1);
                fprintf(stdout, "[sck_recorder] Targeting window PID=%d (%ldx%ld title='%s')\n",
                        targetPid, (long)width, (long)height, bestWin.title ? bestWin.title.UTF8String : "");
            } else {
                fprintf(stderr, "[sck_recorder] Warning: No window found for PID=%d; falling back to main display.\n", targetPid);
            }
        }
        if (!filter) {
            SCDisplay *disp = content.displays.firstObject;
            if (!disp) {
                fprintf(stderr, "[sck_recorder] No active display found.\n");
                return 5;
            }
            filter = [[SCContentFilter alloc] initWithDisplay:disp excludingWindows:@[]];
            width = MIN(1920, ((NSInteger)disp.width) & ~1);
            height = MIN(1080, ((NSInteger)disp.height) & ~1);
        }

        NSError *writerErr = nil;
        NSURL *outUrl = [NSURL fileURLWithPath:outPath];
        AVAssetWriter *writer = [AVAssetWriter assetWriterWithURL:outUrl fileType:AVFileTypeQuickTimeMovie error:&writerErr];
        if (!writer || writerErr) {
            fprintf(stderr, "[sck_recorder] AVAssetWriter init failed: %s\n", writerErr.localizedDescription.UTF8String);
            return 6;
        }

        NSDictionary *videoSettings = @{
            AVVideoCodecKey: AVVideoCodecTypeH264,
            AVVideoWidthKey: @(width),
            AVVideoHeightKey: @(height),
            AVVideoCompressionPropertiesKey: @{
                AVVideoAverageBitRateKey: @(12000000),
                AVVideoMaxKeyFrameIntervalKey: @(30),
            }
        };
        AVAssetWriterInput *vIn = [AVAssetWriterInput assetWriterInputWithMediaType:AVMediaTypeVideo outputSettings:videoSettings];
        vIn.expectsMediaDataInRealTime = YES;
        [writer addInput:vIn];

        NSDictionary *audioSettings = @{
            AVFormatIDKey: @(kAudioFormatMPEG4AAC),
            AVSampleRateKey: @(48000),
            AVNumberOfChannelsKey: @(2),
            AVEncoderBitRateKey: @(192000)
        };
        AVAssetWriterInput *aIn = [AVAssetWriterInput assetWriterInputWithMediaType:AVMediaTypeAudio outputSettings:audioSettings];
        aIn.expectsMediaDataInRealTime = YES;
        [writer addInput:aIn];

        IFScreenRecorder *rec = [[IFScreenRecorder alloc] init];
        rec.writer = writer;
        rec.videoInput = vIn;
        rec.audioInput = aIn;

        SCStreamConfiguration *cfg = [[SCStreamConfiguration alloc] init];
        cfg.width = width;
        cfg.height = height;
        cfg.minimumFrameInterval = CMTimeMake(1, 30);
        cfg.queueDepth = 6;
        cfg.capturesAudio = YES;
        cfg.sampleRate = 48000;
        cfg.channelCount = 2;
        cfg.showsCursor = NO;
        if (@available(macOS 13.0, *)) {
            cfg.excludesCurrentProcessAudio = YES;
        }

        SCStream *stream = [[SCStream alloc] initWithFilter:filter configuration:cfg delegate:rec];
        NSError *addErr = nil;
        if (![stream addStreamOutput:rec type:SCStreamOutputTypeScreen sampleHandlerQueue:rec.sampleQueue error:&addErr] ||
            ![stream addStreamOutput:rec type:SCStreamOutputTypeAudio sampleHandlerQueue:rec.sampleQueue error:&addErr]) {
            fprintf(stderr, "[sck_recorder] addStreamOutput failed: %s\n", addErr.localizedDescription.UTF8String);
            return 7;
        }

        __block NSError *startErr = nil;
        dispatch_semaphore_t startSem = dispatch_semaphore_create(0);
        [stream startCaptureWithCompletionHandler:^(NSError *e) {
            startErr = e;
            dispatch_semaphore_signal(startSem);
        }];
        dispatch_semaphore_wait(startSem, dispatch_time(DISPATCH_TIME_NOW, 10 * NSEC_PER_SEC));
        if (startErr) {
            fprintf(stderr, "[sck_recorder] startCapture failed: %s\n", startErr.localizedDescription.UTF8String);
            return 8;
        }

        usleep((useconds_t)(durationSec * 1000000.0));

        dispatch_semaphore_t stopSem = dispatch_semaphore_create(0);
        [stream stopCaptureWithCompletionHandler:^(NSError *e) {
            dispatch_semaphore_signal(stopSem);
        }];
        dispatch_semaphore_wait(stopSem, dispatch_time(DISPATCH_TIME_NOW, 10 * NSEC_PER_SEC));

        dispatch_sync(rec.sampleQueue, ^{
            rec.finished = YES;
            if (rec.startedSession && writer.status == AVAssetWriterStatusWriting) {
                [vIn markAsFinished];
                [aIn markAsFinished];
            }
        });

        BOOL finishOk = NO;
        if (rec.startedSession && writer.status == AVAssetWriterStatusWriting) {
            dispatch_semaphore_t finSem = dispatch_semaphore_create(0);
            [writer finishWritingWithCompletionHandler:^{
                dispatch_semaphore_signal(finSem);
            }];
            dispatch_semaphore_wait(finSem, dispatch_time(DISPATCH_TIME_NOW, 15 * NSEC_PER_SEC));
            finishOk = (writer.status == AVAssetWriterStatusCompleted);
        }

        double vDur = (CMTIME_IS_VALID(rec.firstVideoPTS) && CMTIME_IS_VALID(rec.lastVideoPTS))
            ? CMTimeGetSeconds(CMTimeSubtract(rec.lastVideoPTS, rec.firstVideoPTS)) : 0.0;
        double aDur = (CMTIME_IS_VALID(rec.firstAudioPTS) && CMTIME_IS_VALID(rec.lastAudioPTS))
            ? CMTimeGetSeconds(CMTimeSubtract(rec.lastAudioPTS, rec.firstAudioPTS)) : 0.0;
        double avStartDiffMs = (CMTIME_IS_VALID(rec.firstVideoPTS) && CMTIME_IS_VALID(rec.firstAudioPTS))
            ? (CMTimeGetSeconds(CMTimeSubtract(rec.firstAudioPTS, rec.firstVideoPTS)) * 1000.0) : 0.0;
        unsigned long long bytes = [[[NSFileManager defaultManager] attributesOfItemAtPath:outPath error:nil] fileSize];

        NSString *json = [NSString stringWithFormat:
            @"{\n"
            @"  \"outputPath\": \"%@\",\n"
            @"  \"finishOk\": %@,\n"
            @"  \"width\": %ld,\n"
            @"  \"height\": %ld,\n"
            @"  \"videoFrames\": %ld,\n"
            @"  \"audioBuffers\": %ld,\n"
            @"  \"videoDurationSec\": %.3f,\n"
            @"  \"audioDurationSec\": %.3f,\n"
            @"  \"avFirstPtsOffsetMs\": %.2f,\n"
            @"  \"fileBytes\": %llu,\n"
            @"  \"writerStatus\": %ld\n"
            @"}\n",
            outPath, finishOk ? @"true" : @"false", (long)width, (long)height,
            (long)rec.videoFrames, (long)rec.audioBuffers, vDur, aDur, avStartDiffMs, bytes, (long)writer.status];

        if (statsPath) {
            [json writeToFile:statsPath atomically:YES encoding:NSUTF8StringEncoding error:nil];
        }
        printf("%s", json.UTF8String);
        return (finishOk && rec.videoFrames > 0) ? 0 : 9;
    }
}
