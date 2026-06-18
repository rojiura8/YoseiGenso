using System;
using System.Linq;
using NAudio.Dsp;
using NAudio.Wave;

namespace YoseiGenso.Audio
{
    public class YoseiEffectProvider : ISampleProvider
    {
        private readonly ISampleProvider _source;
        private readonly SmbPitchShifter _pitchShifter = new();

        public bool IsFxActive { get; set; } = true;

        public float Pitch { get; set; } = 1.0f;
        public float Formant { get; set; } = 1.0f;
        public float KeroKero { get; set; } = 0.0f;

        public float GateThreshold { get; set; } = -60.0f;
        public float CompThreshold { get; set; } = -20.0f;
        public float CompRatio { get; set; } = 1.0f;
        public float OutputVolume { get; set; } = 1.0f;

        // 修正: 初期化時に確定し、稼働中の変更を防ぐ
        public bool ForceMono { get; }

        public float Eq1 { get; set; } = 0;
        public float Eq2 { get; set; } = 0;
        public float Eq3 { get; set; } = 0;
        public float Eq4 { get; set; } = 0;
        public float Eq5 { get; set; } = 0;

        public bool[] ActiveNotes { get; } = new bool[12];
        public float LastInPeak { get; private set; }
        public float LastOutPeak { get; private set; }
        public float[] WaveformBuffer { get; } = new float[1024];

        // 修正: WaveFormatを不変（readonly）にする
        private readonly WaveFormat _waveFormat;
        public WaveFormat WaveFormat => _waveFormat;

        private readonly BiQuadFilter[] _filters = new BiQuadFilter[5];
        private BiQuadFilter _formantLow = null!;
        private BiQuadFilter _formantHigh = null!;

        private float _smoothedAutoTuneRatio = 1.0f;
        private float _keroPhase = 0;

        private float _gateGain = 1.0f;
        private float _compEnv = 0.0f;
        private float _compGain = 1.0f;
        private float _gateAttackCoef, _gateReleaseCoef, _compAttackCoef, _compReleaseCoef;

        public YoseiEffectProvider(ISampleProvider source, bool forceMono)
        {
            _source = source;
            ForceMono = forceMono;
            _waveFormat = WaveFormat.CreateIeeeFloatWaveFormat(_source.WaveFormat.SampleRate, ForceMono ? 1 : 2);

            for (int i = 0; i < 12; i++) ActiveNotes[i] = true;
            InitFilters();
            InitDynamics();
        }

        private void InitDynamics()
        {
            int sr = _source.WaveFormat.SampleRate;
            _gateAttackCoef = (float)Math.Exp(-1.0 / (sr * 0.005));
            _gateReleaseCoef = (float)Math.Exp(-1.0 / (sr * 0.100));
            _compAttackCoef = (float)Math.Exp(-1.0 / (sr * 0.005));
            _compReleaseCoef = (float)Math.Exp(-1.0 / (sr * 0.050));
        }

        private void InitFilters()
        {
            int sr = WaveFormat.SampleRate;
            _filters[0] = BiQuadFilter.PeakingEQ(sr, 100, 1.0f, 0);
            _filters[1] = BiQuadFilter.PeakingEQ(sr, 400, 1.0f, 0);
            _filters[2] = BiQuadFilter.PeakingEQ(sr, 1000, 1.0f, 0);
            _filters[3] = BiQuadFilter.PeakingEQ(sr, 4000, 1.0f, 0);
            _filters[4] = BiQuadFilter.PeakingEQ(sr, 8000, 1.0f, 0);

            _formantLow = BiQuadFilter.LowShelf(sr, 300, 1.0f, 0);
            _formantHigh = BiQuadFilter.HighShelf(sr, 2000, 1.0f, 0);
        }

        private void UpdateFilters()
        {
            int sr = WaveFormat.SampleRate;
            _filters[0].SetPeakingEq(sr, 100, 1.0f, Eq1);
            _filters[1].SetPeakingEq(sr, 400, 1.0f, Eq2);
            _filters[2].SetPeakingEq(sr, 1000, 1.0f, Eq3);
            _filters[3].SetPeakingEq(sr, 4000, 1.0f, Eq4);
            _filters[4].SetPeakingEq(sr, 8000, 1.0f, Eq5);

            float fValue = Formant;
            float lowGain = 0;
            float highGain = 0;

            if (fValue < 1.0f)
            {
                lowGain = (1.0f - fValue) * 15.0f;
                highGain = -(1.0f - fValue) * 15.0f;
            }
            else if (fValue > 1.0f)
            {
                lowGain = -(fValue - 1.0f) * 15.0f;
                highGain = (fValue - 1.0f) * 15.0f;
            }

            _formantLow = BiQuadFilter.LowShelf(sr, 300, 1.0f, lowGain);
            _formantHigh = BiQuadFilter.HighShelf(sr, 2000, 1.0f, highGain);
        }

        private float DetectPitch(float[] buffer, int sampleRate)
        {
            int n = buffer.Length;
            if (n == 0) return 0;

            float rms = 0;
            for (int i = 0; i < n; i++) rms += buffer[i] * buffer[i];
            rms = (float)Math.Sqrt(rms / n);

            if (rms < 0.02f) return 0;

            float[] lpBuffer = new float[n];
            lpBuffer[0] = buffer[0];
            for (int i = 1; i < n; i++) lpBuffer[i] = lpBuffer[i - 1] * 0.5f + buffer[i] * 0.5f;

            float maxCorrelation = 0;
            int bestLag = 0;
            int minLag = sampleRate / 800;
            int maxLag = sampleRate / 80;
            if (maxLag >= n) maxLag = n - 1;

            for (int lag = minLag; lag <= maxLag; lag++)
            {
                float correlation = 0;
                for (int i = 0; i < n - lag; i++) correlation += lpBuffer[i] * lpBuffer[i + lag];
                if (correlation > maxCorrelation)
                {
                    maxCorrelation = correlation;
                    bestLag = lag;
                }
            }
            if (bestLag > 0) return (float)sampleRate / bestLag;
            return 0;
        }

        private float GetAutoTuneRatio(float f0, float keroAmount)
        {
            if (f0 <= 0 || keroAmount <= 0.01f) return 1.0f;
            double dNote = 69 + 12 * Math.Log2(f0 / 440.0);
            int targetNote = SnapToScale((int)Math.Round(dNote));
            float targetF0 = 440.0f * (float)Math.Pow(2, (targetNote - 69) / 12.0);
            return 1.0f + ((targetF0 / f0) - 1.0f) * keroAmount;
        }

        private int SnapToScale(int note)
        {
            int noteClass = note % 12;
            if (noteClass < 0) noteClass += 12;
            if (ActiveNotes[noteClass]) return note;
            for (int i = 1; i <= 6; i++)
            {
                int up = (note + i) % 12; if (up < 0) up += 12;
                if (ActiveNotes[up]) return note + i;
                int down = (note - i) % 12; if (down < 0) down += 12;
                if (ActiveNotes[down]) return note - i;
            }
            return note;
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int outChannels = WaveFormat.Channels;
            int frames = count / outChannels;

            int sourceChannels = _source.WaveFormat.Channels;
            int sourceCount = frames * sourceChannels;
            float[] sourceBuffer = new float[sourceCount];

            int read = _source.Read(sourceBuffer, 0, sourceCount);
            if (read < sourceCount) Array.Clear(sourceBuffer, read, sourceCount - read);

            LastInPeak = 0;
            float[] monoBuffer = new float[frames];

            float linearGateThresh = (float)Math.Pow(10, GateThreshold / 20.0);
            float maxReduction = (0.0f - CompThreshold) - ((0.0f - CompThreshold) / CompRatio);
            float makeupGain = (float)Math.Pow(10, (maxReduction * 0.5f) / 20.0);

            for (int i = 0; i < frames; i++)
            {
                float s = 0;
                for (int c = 0; c < sourceChannels; c++) s += sourceBuffer[i * sourceChannels + c];
                s = (float)Math.Tanh(s);

                if (IsFxActive)
                {
                    float absS = Math.Abs(s);

                    // Gate
                    float targetGateGain = (absS > linearGateThresh) ? 1.0f : 0.0f;
                    _gateGain = (targetGateGain > _gateGain)
                        ? _gateAttackCoef * _gateGain + (1 - _gateAttackCoef) * targetGateGain
                        : _gateReleaseCoef * _gateGain + (1 - _gateReleaseCoef) * targetGateGain;
                    s *= _gateGain;

                    // Comp
                    _compEnv = (absS > _compEnv)
                        ? _compAttackCoef * _compEnv + (1 - _compAttackCoef) * absS
                        : _compReleaseCoef * _compEnv + (1 - _compReleaseCoef) * absS;

                    if (_compEnv > 0.0001f && CompRatio > 1.0f)
                    {
                        float envDb = 20.0f * (float)Math.Log10(_compEnv);
                        if (envDb > CompThreshold)
                        {
                            float overshoot = envDb - CompThreshold;
                            float gainReductionDb = overshoot - (overshoot / CompRatio);
                            float targetCompGain = (float)Math.Pow(10, -gainReductionDb / 20.0);
                            _compGain = _compAttackCoef * _compGain + (1 - _compAttackCoef) * targetCompGain;
                        }
                        else
                        {
                            _compGain = _compReleaseCoef * _compGain + (1 - _compReleaseCoef) * 1.0f;
                        }
                        s *= (_compGain * makeupGain);
                    }
                }

                monoBuffer[i] = s;
                LastInPeak = Math.Max(LastInPeak, Math.Abs(s));
            }

            if (!IsFxActive)
            {
                LastOutPeak = 0;
                for (int i = 0; i < frames; i++)
                {
                    float s = monoBuffer[i];
                    s *= OutputVolume;
                    s = Math.Clamp(s, -1.0f, 1.0f);
                    for (int c = 0; c < outChannels; c++) buffer[offset + (i * outChannels) + c] = s;
                    LastOutPeak = Math.Max(LastOutPeak, Math.Abs(s));
                    if (i < WaveformBuffer.Length) WaveformBuffer[i] = s;
                }
                return count;
            }

            float f0 = DetectPitch(monoBuffer, WaveFormat.SampleRate);
            float targetRatio = GetAutoTuneRatio(f0, KeroKero);
            if (f0 > 0) _smoothedAutoTuneRatio += (targetRatio - _smoothedAutoTuneRatio) * (0.15f + (KeroKero * 0.4f));
            else _smoothedAutoTuneRatio += (1.0f - _smoothedAutoTuneRatio) * 0.05f;

            UpdateFilters();
            for (int i = 0; i < frames; i++)
            {
                float s = monoBuffer[i];
                for (int f = 0; f < 5; f++) s = _filters[f].Transform(s);
                s = _formantLow.Transform(s);
                s = _formantHigh.Transform(s);
                monoBuffer[i] = s;
            }

            float finalPitch = Math.Clamp(Pitch * _smoothedAutoTuneRatio, 0.5f, 2.0f);
            float[] processBuffer = new float[frames];
            if (Math.Abs(finalPitch - 1.0f) > 0.01f) _pitchShifter.PitchShift(finalPitch, frames, WaveFormat.SampleRate, monoBuffer, processBuffer);
            else Array.Copy(monoBuffer, processBuffer, frames);

            LastOutPeak = 0;
            float baseKeroFreq = 50.0f + (Formant * 200.0f);
            float keroPhaseStep = (float)(2.0 * Math.PI * baseKeroFreq / WaveFormat.SampleRate);

            for (int i = 0; i < frames; i++)
            {
                float s = processBuffer[i];
                if (KeroKero > 0)
                {
                    float mod = (float)Math.Sin(_keroPhase);
                    s = s * (1.0f - (KeroKero * 0.3f)) + (s * mod * KeroKero * 0.3f);
                    _keroPhase += keroPhaseStep;
                    if (_keroPhase > Math.PI * 2) _keroPhase -= (float)(Math.PI * 2);
                }

                s *= OutputVolume;
                s = (float)Math.Tanh(s);

                for (int c = 0; c < outChannels; c++) buffer[offset + (i * outChannels) + c] = s;
                LastOutPeak = Math.Max(LastOutPeak, Math.Abs(s));
                if (i < WaveformBuffer.Length) WaveformBuffer[i] = s;
            }

            return count;
        }
    }
}