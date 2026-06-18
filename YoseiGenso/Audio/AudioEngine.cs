using System;
using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace YoseiGenso.Audio
{
    public class AudioEngine
    {
        private IWaveIn? _capture;
        private WasapiOut? _render;
        private BufferedWaveProvider? _buffer;
        private YoseiEffectProvider? _effectProvider;

        public Action<string>? OnError { get; set; }

        // --- 🚨【新規】エンジン再起動時に備えたパラメータのバックフィールド（記憶領域） ---
        private bool _isFxActive = true;
        private float _pitch = 1.0f;
        private float _formant = 1.0f;
        private float _keroKero = 0.0f;
        private float _gateThreshold = -60.0f;
        private float _compThreshold = -20.0f;
        private float _compRatio = 1.0f;
        private float _outputVolume = 1.0f;
        private bool _forceMono = true;
        private float _eq1, _eq2, _eq3, _eq4, _eq5;
        private readonly bool[] _activeNotes = new bool[12] { true, true, true, true, true, true, true, true, true, true, true, true };

        // プロパティへの代入時、記憶領域と実際のエフェクト層の両方を更新する
        public bool IsFxActive { get => _isFxActive; set { _isFxActive = value; if (_effectProvider != null) _effectProvider.IsFxActive = value; } }
        public float Pitch { get => _pitch; set { _pitch = value; if (_effectProvider != null) _effectProvider.Pitch = value; } }
        public float Formant { get => _formant; set { _formant = value; if (_effectProvider != null) _effectProvider.Formant = value; } }
        public float KeroKero { get => _keroKero; set { _keroKero = value; if (_effectProvider != null) _effectProvider.KeroKero = value; } }

        public float GateThreshold { get => _gateThreshold; set { _gateThreshold = value; if (_effectProvider != null) _effectProvider.GateThreshold = value; } }
        public float CompThreshold { get => _compThreshold; set { _compThreshold = value; if (_effectProvider != null) _effectProvider.CompThreshold = value; } }
        public float CompRatio { get => _compRatio; set { _compRatio = value; if (_effectProvider != null) _effectProvider.CompRatio = value; } }
        public float OutputVolume { get => _outputVolume; set { _outputVolume = value; if (_effectProvider != null) _effectProvider.OutputVolume = value; } }

        public bool ForceMono { get => _forceMono; set => _forceMono = value; }

        public float Eq1 { get => _eq1; set { _eq1 = value; if (_effectProvider != null) _effectProvider.Eq1 = value; } }
        public float Eq2 { get => _eq2; set { _eq2 = value; if (_effectProvider != null) _effectProvider.Eq2 = value; } }
        public float Eq3 { get => _eq3; set { _eq3 = value; if (_effectProvider != null) _effectProvider.Eq3 = value; } }
        public float Eq4 { get => _eq4; set { _eq4 = value; if (_effectProvider != null) _effectProvider.Eq4 = value; } }
        public float Eq5 { get => _eq5; set { _eq5 = value; if (_effectProvider != null) _effectProvider.Eq5 = value; } }

        public void UpdateScale(bool[] activeNotes)
        {
            for (int i = 0; i < 12; i++) _activeNotes[i] = activeNotes[i];
            if (_effectProvider != null)
            {
                for (int i = 0; i < 12; i++) _effectProvider.ActiveNotes[i] = activeNotes[i];
            }
        }

        public void Start(MMDevice inputDevice, MMDevice outputDevice, bool useLoopback, MMDevice? loopbackDevice)
        {
            Stop();

            try
            {
                if (useLoopback && loopbackDevice != null)
                {
                    _capture = new WasapiLoopbackCapture(loopbackDevice);
                }
                else
                {
                    _capture = new WasapiCapture(inputDevice, false, 50);
                }

                _buffer = new BufferedWaveProvider(_capture.WaveFormat)
                {
                    DiscardOnBufferOverflow = true,
                    ReadFully = true
                };

                _capture.DataAvailable += (s, a) =>
                {
                    if (_buffer == null) return;
                    if (_buffer.BufferedDuration.TotalMilliseconds > 120) _buffer.ClearBuffer();
                    _buffer.AddSamples(a.Buffer, 0, a.BytesRecorded);
                };

                var sampleProvider = _buffer.ToSampleProvider();
                _effectProvider = new YoseiEffectProvider(sampleProvider, _forceMono);

                // 🚨【最重要修正】エンジンが再起動して新しく作られたエフェクトプロバイダに対して、
                // 記憶しておいた設定（ユーザーが選んだプリセット値）を即座に再適用して復元する
                _effectProvider.IsFxActive = _isFxActive;
                _effectProvider.Pitch = _pitch;
                _effectProvider.Formant = _formant;
                _effectProvider.KeroKero = _keroKero;
                _effectProvider.GateThreshold = _gateThreshold;
                _effectProvider.CompThreshold = _compThreshold;
                _effectProvider.CompRatio = _compRatio;
                _effectProvider.OutputVolume = _outputVolume;
                _effectProvider.Eq1 = _eq1;
                _effectProvider.Eq2 = _eq2;
                _effectProvider.Eq3 = _eq3;
                _effectProvider.Eq4 = _eq4;
                _effectProvider.Eq5 = _eq5;
                for (int i = 0; i < 12; i++) _effectProvider.ActiveNotes[i] = _activeNotes[i];

                ISampleProvider finalProvider = _effectProvider;

                if (_effectProvider.WaveFormat.SampleRate != outputDevice.AudioClient.MixFormat.SampleRate)
                {
                    finalProvider = new WdlResamplingSampleProvider(_effectProvider, outputDevice.AudioClient.MixFormat.SampleRate);
                }

                _render = new WasapiOut(outputDevice, AudioClientShareMode.Shared, false, 50);
                _render.Init(finalProvider);

                _capture.StartRecording();
                _render.Play();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Audio Engine Error: {ex.Message}");
                OnError?.Invoke($"オーディオの初期化に失敗しました。\n詳細: {ex.Message}");
            }
        }

        public void Stop()
        {
            try { _capture?.StopRecording(); } catch { }
            _capture?.Dispose();
            _capture = null;

            try { _render?.Stop(); } catch { }
            _render?.Dispose();
            _render = null;

            _buffer?.ClearBuffer();
        }

        public float[] GetWaveformSnapshot()
        {
            if (_effectProvider == null) return Array.Empty<float>();
            float[] snap = new float[_effectProvider.WaveformBuffer.Length];
            Array.Copy(_effectProvider.WaveformBuffer, snap, snap.Length);
            return snap;
        }

        public (float InPeak, float OutPeak) GetLevels()
        {
            if (_effectProvider == null) return (0, 0);
            return (_effectProvider.LastInPeak, _effectProvider.LastOutPeak);
        }
    }
}