using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using YoseiGenso.Audio;
using YoseiGenso.Models;

namespace YoseiGenso.ViewModels
{
    public class PianoKey : INotifyPropertyChanged
    {
        public string NoteName { get; set; } = "";
        private bool _isActive;
        public bool IsActive
        {
            get => _isActive;
            set { _isActive = value; OnPropertyChanged(); }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public class MainViewModel : INotifyPropertyChanged
    {
        private readonly AudioEngine _audioEngine;
        private readonly string _profilesDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Profiles");

        public ObservableCollection<MMDevice> InputDevices { get; } = new();
        public ObservableCollection<MMDevice> OutputDevices { get; } = new();
        public ObservableCollection<MMDevice> LoopbackDevices { get; } = new();

        private MMDevice? _selectedInput;
        public MMDevice? SelectedInput { get => _selectedInput; set { if (_selectedInput == value) return; _selectedInput = value; OnPropertyChanged(); RestartAudio(); } }

        private MMDevice? _selectedOutput;
        public MMDevice? SelectedOutput { get => _selectedOutput; set { if (_selectedOutput == value) return; _selectedOutput = value; OnPropertyChanged(); RestartAudio(); } }

        private MMDevice? _selectedLoopback;
        public MMDevice? SelectedLoopback { get => _selectedLoopback; set { if (_selectedLoopback == value) return; _selectedLoopback = value; OnPropertyChanged(); RestartAudio(); } }

        private bool _useLoopback;
        public bool UseLoopback { get => _useLoopback; set { if (_useLoopback == value) return; _useLoopback = value; OnPropertyChanged(); RestartAudio(); } }

        private bool _forceMono = true;
        public bool ForceMono
        {
            get => _forceMono;
            set
            {
                if (_forceMono == value) return; // 🚨【新規】値が変わっていないなら再起動をスキップ
                _forceMono = value;
                _audioEngine.ForceMono = value;
                OnPropertyChanged();
                RestartAudio();
            }
        }

        private bool _isFxActive = true;
        public bool IsFxActive { get => _isFxActive; set { _isFxActive = value; _audioEngine.IsFxActive = value; OnPropertyChanged(); } }

        public float Pitch { get => _audioEngine.Pitch; set { _audioEngine.Pitch = Math.Clamp(value, 0.5f, 2.0f); OnPropertyChanged(); } }
        public float Formant { get => _audioEngine.Formant; set { _audioEngine.Formant = Math.Clamp(value, 0.0f, 2.0f); OnPropertyChanged(); } }
        public float KeroKero { get => _audioEngine.KeroKero; set { _audioEngine.KeroKero = Math.Clamp(value, 0.0f, 1.0f); OnPropertyChanged(); } }

        public float GateThreshold { get => _audioEngine.GateThreshold; set { _audioEngine.GateThreshold = Math.Clamp(value, -80.0f, 0.0f); OnPropertyChanged(); } }
        public float CompThreshold { get => _audioEngine.CompThreshold; set { _audioEngine.CompThreshold = Math.Clamp(value, -60.0f, 0.0f); OnPropertyChanged(); } }
        public float CompRatio { get => _audioEngine.CompRatio; set { _audioEngine.CompRatio = Math.Clamp(value, 1.0f, 10.0f); OnPropertyChanged(); } }
        public float OutputVolume { get => _audioEngine.OutputVolume; set { _audioEngine.OutputVolume = Math.Clamp(value, 0.0f, 2.0f); OnPropertyChanged(); } }

        public float Eq1 { get => _audioEngine.Eq1; set { _audioEngine.Eq1 = value; OnPropertyChanged(); } }
        public float Eq2 { get => _audioEngine.Eq2; set { _audioEngine.Eq2 = value; OnPropertyChanged(); } }
        public float Eq3 { get => _audioEngine.Eq3; set { _audioEngine.Eq3 = value; OnPropertyChanged(); } }
        public float Eq4 { get => _audioEngine.Eq4; set { _audioEngine.Eq4 = value; OnPropertyChanged(); } }
        public float Eq5 { get => _audioEngine.Eq5; set { _audioEngine.Eq5 = value; OnPropertyChanged(); } }

        public ObservableCollection<string> RootKeys { get; } = new() { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };
        private string _selectedRootKey = "C";
        public string SelectedRootKey { get => _selectedRootKey; set { _selectedRootKey = value; OnPropertyChanged(); ApplyScalePreset(); } }

        public ObservableCollection<string> ScalePresets { get; } = new() { "Chromatic", "Major", "Minor", "Pentatonic" };
        private string _selectedScale = "Chromatic";
        public string SelectedScale { get => _selectedScale; set { _selectedScale = value; OnPropertyChanged(); ApplyScalePreset(); } }

        public ObservableCollection<PianoKey> PianoKeys { get; } = new();

        public ObservableCollection<string> AvailablePresets { get; } = new();
        private string? _selectedPreset;
        public string? SelectedPreset
        {
            get => _selectedPreset;
            set
            {
                bool changed = _selectedPreset != value;
                _selectedPreset = value;
                OnPropertyChanged();
                if (changed) ApplySelectedPreset();
            }
        }

        public ICommand SaveProfileCommand { get; }
        public ICommand LoadProfileCommand { get; }
        public ICommand ResetFxCommand { get; }

        public MainViewModel()
        {
            _audioEngine = new AudioEngine();
            _audioEngine.OnError = msg => MessageBox.Show(msg, "妖声幻装 - Audio Error", MessageBoxButton.OK, MessageBoxImage.Error);

            SaveProfileCommand = new RelayCommand(_ => SaveProfile());
            LoadProfileCommand = new RelayCommand(_ => LoadProfile());
            ResetFxCommand = new RelayCommand(_ => ResetFx());

            if (!Directory.Exists(_profilesDir)) Directory.CreateDirectory(_profilesDir);

            InitPianoKeys();
            LoadDevices();
            LoadAvailablePresets();
        }

        private void LoadAvailablePresets()
        {
            AvailablePresets.Clear();
            AvailablePresets.Add("[妖] 妖怪 (Yokai)");
            AvailablePresets.Add("[幻] 電脳 (Cyber)");
            AvailablePresets.Add("[森] 精霊 (Forest)");

            if (Directory.Exists(_profilesDir))
            {
                var files = Directory.GetFiles(_profilesDir, "*.yosei");
                foreach (var file in files)
                {
                    AvailablePresets.Add(Path.GetFileNameWithoutExtension(file));
                }
            }
        }

        private void ApplySelectedPreset()
        {
            if (string.IsNullOrEmpty(SelectedPreset)) return;

            switch (SelectedPreset)
            {
                case "[妖] 妖怪 (Yokai)":
                    Pitch = 0.75f; Formant = 0.85f; KeroKero = 0.0f;
                    GateThreshold = -45.0f; CompThreshold = -25.0f; CompRatio = 3.0f;
                    Eq1 = 4.0f; Eq2 = 2.0f; Eq3 = 0.0f; Eq4 = -2.0f; Eq5 = -4.0f;
                    SelectedScale = "Minor"; OutputVolume = 1.2f; ForceMono = true;
                    break;
                case "[幻] 電脳 (Cyber)":
                    Pitch = 1.25f; Formant = 1.15f; KeroKero = 0.9f;
                    GateThreshold = -50.0f; CompThreshold = -30.0f; CompRatio = 5.0f;
                    Eq1 = -3.0f; Eq2 = -1.0f; Eq3 = 2.0f; Eq4 = 4.0f; Eq5 = 6.0f;
                    SelectedScale = "Pentatonic"; OutputVolume = 1.0f; ForceMono = true;
                    break;
                case "[森] 精霊 (Forest)":
                    Pitch = 1.15f; Formant = 1.05f; KeroKero = 0.2f;
                    GateThreshold = -55.0f; CompThreshold = -20.0f; CompRatio = 2.0f;
                    Eq1 = -1.0f; Eq2 = 0.0f; Eq3 = 1.0f; Eq4 = 3.0f; Eq5 = 2.0f;
                    SelectedScale = "Major"; OutputVolume = 1.1f; ForceMono = true;
                    break;
                default:
                    string path = Path.Combine(_profilesDir, SelectedPreset + ".yosei");
                    if (File.Exists(path))
                    {
                        try
                        {
                            var data = JsonSerializer.Deserialize<ProfileData>(File.ReadAllText(path));
                            if (data != null) ApplyProfileData(data);
                        }
                        catch (Exception ex) { MessageBox.Show($"Preset load failed: {ex.Message}"); }
                    }
                    break;
            }
        }

        private void ApplyProfileData(ProfileData data)
        {
            IsFxActive = data.IsFxActive;
            Pitch = data.Pitch; Formant = data.Formant; KeroKero = data.KeroKero;
            GateThreshold = data.GateThreshold; CompThreshold = data.CompThreshold; CompRatio = data.CompRatio;
            OutputVolume = data.OutputVolume;
            Eq1 = data.Eq1; Eq2 = data.Eq2; Eq3 = data.Eq3; Eq4 = data.Eq4; Eq5 = data.Eq5;
            ForceMono = data.ForceMono;
            if (!string.IsNullOrEmpty(data.RootKey)) SelectedRootKey = data.RootKey;
            SelectedScale = data.ScalePreset;
            for (int i = 0; i < 12 && i < data.ActiveNotes.Count; i++) PianoKeys[i].IsActive = data.ActiveNotes[i];
        }

        private void InitPianoKeys()
        {
            foreach (var note in RootKeys)
            {
                var key = new PianoKey { NoteName = note, IsActive = true };
                key.PropertyChanged += (s, e) => UpdateEngineScale();
                PianoKeys.Add(key);
            }
        }

        private void ApplyScalePreset()
        {
            int rootIndex = RootKeys.IndexOf(SelectedRootKey);
            if (rootIndex == -1) rootIndex = 0;

            int[] intervals = SelectedScale switch
            {
                "Major" => new[] { 0, 2, 4, 5, 7, 9, 11 },
                "Minor" => new[] { 0, 2, 3, 5, 7, 8, 10 },
                "Pentatonic" => new[] { 0, 2, 4, 7, 9 },
                _ => new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 }
            };

            var activeIndices = intervals.Select(i => (i + rootIndex) % 12).ToArray();
            for (int i = 0; i < 12; i++) PianoKeys[i].IsActive = activeIndices.Contains(i);
        }

        private void UpdateEngineScale() => _audioEngine.UpdateScale(PianoKeys.Select(k => k.IsActive).ToArray());

        private void ResetFx()
        {
            _selectedPreset = null;
            OnPropertyChanged(nameof(SelectedPreset));

            Pitch = 1.0f; Formant = 1.0f; KeroKero = 0.0f;
            GateThreshold = -60.0f; CompThreshold = -20.0f; CompRatio = 1.0f; OutputVolume = 1.0f;
            Eq1 = 0; Eq2 = 0; Eq3 = 0; Eq4 = 0; Eq5 = 0;
            SelectedRootKey = "C"; SelectedScale = "Chromatic";
        }

        private void SaveProfile()
        {
            var dlg = new SaveFileDialog
            {
                Filter = "Yosei Profile|*.yosei",
                DefaultExt = ".yosei",
                InitialDirectory = _profilesDir
            };
            if (dlg.ShowDialog() == true)
            {
                var data = new ProfileData
                {
                    IsFxActive = IsFxActive,
                    Pitch = Pitch,
                    Formant = Formant,
                    KeroKero = KeroKero,
                    GateThreshold = GateThreshold,
                    CompThreshold = CompThreshold,
                    CompRatio = CompRatio,
                    OutputVolume = OutputVolume,
                    Eq1 = Eq1,
                    Eq2 = Eq2,
                    Eq3 = Eq3,
                    Eq4 = Eq4,
                    Eq5 = Eq5,
                    ForceMono = ForceMono,
                    RootKey = SelectedRootKey,
                    ScalePreset = SelectedScale,
                    ActiveNotes = PianoKeys.Select(k => k.IsActive).ToList()
                };
                File.WriteAllText(dlg.FileName, JsonSerializer.Serialize(data));

                if (Path.GetDirectoryName(dlg.FileName) == _profilesDir)
                {
                    LoadAvailablePresets();
                    SelectedPreset = Path.GetFileNameWithoutExtension(dlg.FileName);
                }
            }
        }

        private void LoadProfile()
        {
            var dlg = new OpenFileDialog
            {
                Filter = "Yosei Profile|*.yosei",
                InitialDirectory = _profilesDir
            };
            if (dlg.ShowDialog() == true)
            {
                try
                {
                    var data = JsonSerializer.Deserialize<ProfileData>(File.ReadAllText(dlg.FileName));
                    if (data != null) ApplyProfileData(data);

                    if (Path.GetDirectoryName(dlg.FileName) == _profilesDir)
                    {
                        _selectedPreset = Path.GetFileNameWithoutExtension(dlg.FileName);
                        OnPropertyChanged(nameof(SelectedPreset));
                    }
                }
                catch (Exception ex) { MessageBox.Show($"Load failed: {ex.Message}"); }
            }
        }

        private void LoadDevices()
        {
            InputDevices.Clear();
            OutputDevices.Clear();
            LoopbackDevices.Clear();

            var enumerator = new MMDeviceEnumerator();

            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            {
                InputDevices.Add(device);
            }

            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                OutputDevices.Add(device);
                LoopbackDevices.Add(device);
            }

            SelectedInput = InputDevices.FirstOrDefault();
            SelectedOutput = OutputDevices.FirstOrDefault();
            SelectedLoopback = LoopbackDevices.FirstOrDefault();
        }

        private void RestartAudio()
        {
            if (SelectedOutput != null)
            {
                if (UseLoopback && SelectedLoopback == null) return;
                if (!UseLoopback && SelectedInput == null) return;

                _audioEngine.Start(SelectedInput!, SelectedOutput, UseLoopback, SelectedLoopback);
            }
        }

        public float[] GetWaveform() => _audioEngine.GetWaveformSnapshot();
        public (float InPeak, float OutPeak) GetLevels() => _audioEngine.GetLevels();

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}