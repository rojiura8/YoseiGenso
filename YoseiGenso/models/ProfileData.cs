using System.Collections.Generic;

namespace YoseiGenso.Models
{
    public class ProfileData
    {
        public bool IsFxActive { get; set; } = true;
        public float Pitch { get; set; } = 1.0f;
        public float Formant { get; set; } = 1.0f;
        public float KeroKero { get; set; } = 0.0f;

        public float GateThreshold { get; set; } = -60.0f;
        public float CompThreshold { get; set; } = -20.0f;
        public float CompRatio { get; set; } = 1.0f;
        public float OutputVolume { get; set; } = 1.0f; // 新規追加: 出力ボリューム

        public float Eq1 { get; set; } = 0.0f;
        public float Eq2 { get; set; } = 0.0f;
        public float Eq3 { get; set; } = 0.0f;
        public float Eq4 { get; set; } = 0.0f;
        public float Eq5 { get; set; } = 0.0f;

        public bool ForceMono { get; set; } = true;
        public string RootKey { get; set; } = "C";
        public string ScalePreset { get; set; } = "Chromatic";
        public List<bool> ActiveNotes { get; set; } = new();
    }
}