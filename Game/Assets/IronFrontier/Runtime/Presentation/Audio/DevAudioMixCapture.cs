using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Development-only final-mix audio capture attached to the scene's single AudioListener (AV-014-01).
    /// Reads the post-mixer, post-spatializer, post-AudioListener output buffer non-destructively via
    /// OnAudioFilterRead with ZERO allocations, ZERO locks, and ZERO disk writes on the audio thread.
    /// Compiled out completely in non-development builds; zero gameplay authority.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DevAudioMixCapture : MonoBehaviour
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private const int MaxEvents = 256;
        private const float ClipThreshold = 0.9995f;

        private struct CapturedEvent
        {
            public string Type;
            public ulong EntityId;
            public uint EventId;
            public double MonotonicSec;
            public double DspTime;
            public long SampleFrame;
            public string Note;
        }

        private float[] _buffer;
        private int _sampleRate;
        private int _channels;
        private int _maxFrames;
        private int _writtenFrames;
        private int _overflowed;
        private int _capturing; // 0 = false, 1 = true (Volatile)
        private bool _flushed;
        private string _outputWavPath;
        private string _outputEventsPath;
        private string _outputStatsPath;
        private double _startMonotonicSec;
        private double _startDspTime;
        private long _stopwatchFreq;
        private readonly List<CapturedEvent> _events = new List<CapturedEvent>(MaxEvents);
        private readonly object _eventLock = new object();

        public bool IsCapturing => Volatile.Read(ref _capturing) == 1;
        public int SampleRate => _sampleRate;
        public int Channels => _channels;
        public int WrittenFrames => Volatile.Read(ref _writtenFrames);
        public bool Overflowed => Volatile.Read(ref _overflowed) != 0;
        public string OutputWavPath => _outputWavPath;
        public string OutputStatsPath => _outputStatsPath;
        public string OutputEventsPath => _outputEventsPath;

        public void BeginCapture(string wavOutputPath, float maxSeconds = 20f)
        {
            if (string.IsNullOrWhiteSpace(wavOutputPath))
            {
                throw new ArgumentException("wavOutputPath must not be empty.", nameof(wavOutputPath));
            }

            if (GetComponent<AudioListener>() == null)
            {
                Debug.LogWarning("[DevAudioMixCapture] Should be attached to the active AudioListener GameObject to capture the full final mix.");
            }

            _outputWavPath = wavOutputPath;
            string dir = Path.GetDirectoryName(wavOutputPath);
            string stem = Path.GetFileNameWithoutExtension(wavOutputPath);
            _outputEventsPath = string.IsNullOrEmpty(dir) ? stem + "_events.jsonl" : Path.Combine(dir, stem + "_events.jsonl");
            _outputStatsPath = string.IsNullOrEmpty(dir) ? stem + "_stats.json" : Path.Combine(dir, stem + "_stats.json");

            AudioConfiguration cfg = AudioSettings.GetConfiguration();
            _sampleRate = cfg.sampleRate > 0 ? cfg.sampleRate : 48000;
            _channels = cfg.speakerMode == AudioSpeakerMode.Mono ? 1 : 2;
            float clampedSec = Mathf.Clamp(maxSeconds, 1f, 180f);
            _maxFrames = Mathf.CeilToInt(_sampleRate * clampedSec);
            // Allocate safely up front for up to stereo; if runtime delivers more channels we downmix safely to _channels.
            _buffer = new float[_maxFrames * _channels];
            Volatile.Write(ref _writtenFrames, 0);
            Volatile.Write(ref _overflowed, 0);
            _flushed = false;
            _stopwatchFreq = Stopwatch.Frequency;
            _startMonotonicSec = (double)Stopwatch.GetTimestamp() / _stopwatchFreq;
            _startDspTime = AudioSettings.dspTime;

            lock (_eventLock)
            {
                _events.Clear();
            }

            Volatile.Write(ref _capturing, 1);
            RecordEvent("capture_started", 0UL, 0u, $"sr={_sampleRate},ch={_channels},maxSec={clampedSec:F2}");
            Debug.Log($"[DevAudioMixCapture] Started final-mix capture: {wavOutputPath} ({_sampleRate} Hz, {_channels} ch, max {clampedSec:F1}s)");
        }

        public void RecordEvent(string eventType, ulong entityId, uint eventId, string note = "")
        {
            if (_stopwatchFreq <= 0) _stopwatchFreq = Stopwatch.Frequency;
            double monoNow = (double)Stopwatch.GetTimestamp() / _stopwatchFreq;
            var ev = new CapturedEvent
            {
                Type = eventType ?? "event",
                EntityId = entityId,
                EventId = eventId,
                MonotonicSec = monoNow - _startMonotonicSec,
                DspTime = AudioSettings.dspTime - _startDspTime,
                SampleFrame = Volatile.Read(ref _writtenFrames),
                Note = note ?? string.Empty
            };
            lock (_eventLock)
            {
                if (_events.Count < MaxEvents)
                {
                    _events.Add(ev);
                }
            }
        }

        /// <summary>
        /// Real-time audio thread callback. Reads final mixed samples non-destructively.
        /// ZERO allocations, ZERO locks, ZERO disk writes, ZERO Unity API calls.
        /// </summary>
        private void OnAudioFilterRead(float[] data, int channels)
        {
            if (Volatile.Read(ref _capturing) == 0) return;
            float[] buf = _buffer;
            if (buf == null || data == null || channels <= 0) return;

            int inFrames = data.Length / channels;
            int writePos = Volatile.Read(ref _writtenFrames);
            int capFrames = _maxFrames;
            int dstCh = _channels;

            int remaining = capFrames - writePos;
            if (remaining <= 0)
            {
                Volatile.Write(ref _overflowed, 1);
                return;
            }

            int copyFrames = inFrames < remaining ? inFrames : remaining;
            if (copyFrames < inFrames)
            {
                Volatile.Write(ref _overflowed, 1);
            }

            if (channels == dstCh)
            {
                int srcLen = copyFrames * channels;
                int dstOffset = writePos * dstCh;
                for (int i = 0; i < srcLen; i++)
                {
                    buf[dstOffset + i] = data[i];
                }
            }
            else if (dstCh == 2 && channels == 1)
            {
                for (int f = 0; f < copyFrames; f++)
                {
                    float s = data[f];
                    int di = (writePos + f) * 2;
                    buf[di] = s;
                    buf[di + 1] = s;
                }
            }
            else
            {
                // Generic channel fold-down (e.g., surround -> stereo/mono) with zero allocs.
                int copyCh = channels < dstCh ? channels : dstCh;
                for (int f = 0; f < copyFrames; f++)
                {
                    int si = f * channels;
                    int di = (writePos + f) * dstCh;
                    for (int c = 0; c < copyCh; c++)
                    {
                        buf[di + c] = data[si + c];
                    }
                    if (dstCh == 2 && channels > 2)
                    {
                        buf[di] = 0.5f * (data[si] + data[si + 2]);
                        buf[di + 1] = 0.5f * (data[si + 1] + data[si + 2]);
                    }
                }
            }

            Volatile.Write(ref _writtenFrames, writePos + copyFrames);
        }

        public bool StopAndFlush(out float peakDbfs, out float rmsDbfs, out int clippedSamples, out double durationSec)
        {
            peakDbfs = -120f;
            rmsDbfs = -120f;
            clippedSamples = 0;
            durationSec = 0.0;

            if (_flushed) return true;
            Volatile.Write(ref _capturing, 0);
            _flushed = true;

            int frames = Mathf.Clamp(Volatile.Read(ref _writtenFrames), 0, _maxFrames);
            if (_buffer == null || string.IsNullOrEmpty(_outputWavPath) || frames <= 0)
            {
                Debug.LogWarning("[DevAudioMixCapture] No audio frames captured.");
                return false;
            }

            string dir = Path.GetDirectoryName(_outputWavPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            int totalSamples = frames * _channels;
            float peak = 0f;
            double sumSq = 0.0;
            int clips = 0;

            for (int i = 0; i < totalSamples; i++)
            {
                float s = _buffer[i];
                float a = s < 0f ? -s : s;
                if (a > peak) peak = a;
                if (a >= ClipThreshold) clips++;
                sumSq += (double)s * s;
            }

            float rms = (float)Math.Sqrt(sumSq / Math.Max(1, totalSamples));
            peakDbfs = peak > 1e-6f ? 20f * Mathf.Log10(peak) : -120f;
            rmsDbfs = rms > 1e-6f ? 20f * Mathf.Log10(rms) : -120f;
            clippedSamples = clips;
            durationSec = (double)frames / _sampleRate;

            WriteWav16BitPcm(_outputWavPath, _buffer, frames, _channels, _sampleRate);

            // Detect first clear energy jump after any recorded firing event for AV sync auditing.
            var onsetNotes = new List<string>();
            var eventsCopy = new List<CapturedEvent>();
            lock (_eventLock)
            {
                eventsCopy.AddRange(_events);
            }

            var jsonl = new StringBuilder();
            double? measuredFireOnsetMs = null;
            double? fireEventSec = null;
            foreach (CapturedEvent ev in eventsCopy)
            {
                double? localOnsetDeltaMs = null;
                if (ev.Type == "fire_dispatched" || ev.Type == "audio_scheduled_fire")
                {
                    if (ev.Type == "fire_dispatched") fireEventSec = ev.MonotonicSec;
                    long onsetFrame = FindOnsetFrameAfter(ev.SampleFrame, frames, thresholdAbs: 0.08f, jumpMultiplier: 2.2f);
                    if (onsetFrame >= 0)
                    {
                        double deltaMs = ((onsetFrame - ev.SampleFrame) / (double)_sampleRate) * 1000.0;
                        localOnsetDeltaMs = deltaMs;
                        if (!measuredFireOnsetMs.HasValue) measuredFireOnsetMs = deltaMs;
                        onsetNotes.Add($"event={ev.EventId}:onsetFrame={onsetFrame},deltaMs={deltaMs:F2}");
                    }
                }

                string deltaField = localOnsetDeltaMs.HasValue
                    ? localOnsetDeltaMs.Value.ToString("F2", CultureInfo.InvariantCulture)
                    : "null";
                jsonl.Append('{')
                    .Append("\"type\":\"").Append(EscapeJson(ev.Type)).Append("\",")
                    .Append("\"entityId\":").Append(ev.EntityId.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append("\"eventId\":").Append(ev.EventId.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append("\"monotonicSec\":").Append(ev.MonotonicSec.ToString("F6", CultureInfo.InvariantCulture)).Append(',')
                    .Append("\"dspTimeSec\":").Append(ev.DspTime.ToString("F6", CultureInfo.InvariantCulture)).Append(',')
                    .Append("\"sampleFrame\":").Append(ev.SampleFrame.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append("\"measuredOnsetDeltaMs\":").Append(deltaField).Append(',')
                    .Append("\"note\":\"").Append(EscapeJson(ev.Note)).Append('"')
                    .AppendLine("}");
            }
            File.WriteAllText(_outputEventsPath, jsonl.ToString(), new UTF8Encoding(false));

            var stats = new StringBuilder();
            stats.AppendLine("{");
            stats.AppendLine($"  \"wavPath\": \"{EscapeJson(_outputWavPath)}\",");
            stats.AppendLine($"  \"eventsPath\": \"{EscapeJson(_outputEventsPath)}\",");
            stats.AppendLine($"  \"sampleRateHz\": {_sampleRate},");
            stats.AppendLine($"  \"channels\": {_channels},");
            stats.AppendLine($"  \"capturedFrames\": {frames},");
            stats.AppendLine($"  \"durationSec\": {durationSec.ToString("F4", CultureInfo.InvariantCulture)},");
            stats.AppendLine($"  \"overflowed\": {(Overflowed ? "true" : "false")},");
            stats.AppendLine($"  \"peakDbfs\": {peakDbfs.ToString("F2", CultureInfo.InvariantCulture)},");
            stats.AppendLine($"  \"rmsDbfs\": {rmsDbfs.ToString("F2", CultureInfo.InvariantCulture)},");
            stats.AppendLine($"  \"clippedSamples\": {clippedSamples},");
            stats.AppendLine($"  \"isNonSilent\": {(peak > 0.002f ? "true" : "false")},");
            stats.AppendLine($"  \"measuredAudioOnsetAfterFireMs\": {(measuredFireOnsetMs.HasValue ? measuredFireOnsetMs.Value.ToString("F2", CultureInfo.InvariantCulture) : "null")},");
            stats.AppendLine($"  \"firstFireEventSec\": {(fireEventSec.HasValue ? fireEventSec.Value.ToString("F4", CultureInfo.InvariantCulture) : "null")},");
            stats.AppendLine($"  \"eventCount\": {eventsCopy.Count},");
            stats.AppendLine($"  \"note\": \"Captured directly from AudioListener.OnAudioFilterRead (post-mixer, post-spatializer, real-time safe buffer).\"");
            stats.AppendLine("}");
            File.WriteAllText(_outputStatsPath, stats.ToString(), new UTF8Encoding(false));

            Debug.Log($"[DevAudioMixCapture] Flushed {frames} frames ({durationSec:F2}s), peak={peakDbfs:F2} dBFS, rms={rmsDbfs:F2} dBFS, clips={clippedSamples}, overflow={Overflowed}.");
            return true;
        }

        private long FindOnsetFrameAfter(long startFrame, int totalFrames, float thresholdAbs, float jumpMultiplier)
        {
            long s0 = Math.Max(0L, startFrame - (long)(_sampleRate * 0.01));
            long preStart = Math.Max(0L, startFrame - (long)(_sampleRate * 0.25));
            double preSum = 0.0;
            int preCount = 0;
            for (long f = preStart; f < startFrame && f < totalFrames; f++)
            {
                int idx = (int)f * _channels;
                for (int c = 0; c < _channels; c++)
                {
                    float a = Math.Abs(_buffer[idx + c]);
                    preSum += a * a;
                    preCount++;
                }
            }
            float baselineRms = preCount > 0 ? (float)Math.Sqrt(preSum / preCount) : 0.005f;
            float trigger = Math.Max(thresholdAbs, baselineRms * jumpMultiplier);

            long endFrame = Math.Min(totalFrames, startFrame + (long)(_sampleRate * 0.5));
            int win = Math.Max(16, _sampleRate / 500); // 2 ms window
            for (long f = s0; f + win < endFrame; f += win / 2)
            {
                float maxWin = 0f;
                for (long k = 0; k < win; k++)
                {
                    int idx = (int)(f + k) * _channels;
                    for (int c = 0; c < _channels; c++)
                    {
                        float a = Math.Abs(_buffer[idx + c]);
                        if (a > maxWin) maxWin = a;
                    }
                }
                if (maxWin >= trigger)
                {
                    return f;
                }
            }
            return -1L;
        }

        private static void WriteWav16BitPcm(string path, float[] buffer, int frames, int channels, int sampleRate)
        {
            int dataBytes = frames * channels * 2;
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + dataBytes);
                bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                bw.Write(Encoding.ASCII.GetBytes("fmt "));
                bw.Write(16);
                bw.Write((short)1); // PCM
                bw.Write((short)channels);
                bw.Write(sampleRate);
                bw.Write(sampleRate * channels * 2);
                bw.Write((short)(channels * 2));
                bw.Write((short)16);
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(dataBytes);

                int totalSamples = frames * channels;
                for (int i = 0; i < totalSamples; i++)
                {
                    float s = buffer[i];
                    if (s > 1f) s = 1f;
                    else if (s < -1f) s = -1f;
                    short pcm = (short)Mathf.RoundToInt(s * 32767f);
                    bw.Write(pcm);
                }
            }
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " ").Replace("\r", " ");
        }

        private void OnApplicationQuit()
        {
            if (!_flushed && IsCapturing)
            {
                StopAndFlush(out _, out _, out _, out _);
            }
        }

        private void OnDestroy()
        {
            if (!_flushed && IsCapturing)
            {
                StopAndFlush(out _, out _, out _, out _);
            }
        }
#endif
    }
}
