using UnityEngine;

namespace CogVR.CogsData
{
    /// <summary>
    /// Synthesizes clean mechanical, steam, chime, and victory AudioClips at runtime
    /// with zero external dependencies.
    /// </summary>
    public static class ProceduralAudio
    {
        private const int SampleRate = 22050;

        public static AudioClip CreateSlideClick()
        {
            int len = (int)(SampleRate * 0.08f);
            float[] data = new float[len];
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)SampleRate;
                float env = Mathf.Exp(-t * 55f);
                float body = Mathf.Sin(2f * Mathf.PI * 190f * t) * 0.6f + Mathf.Sin(2f * Mathf.PI * 420f * t) * 0.3f;
                data[i] = body * env * 0.45f;
            }
            return BuildClip("SFX_Slide", data);
        }

        public static AudioClip CreateChimeBell(float freqHz = 587.33f)
        {
            int len = (int)(SampleRate * 1.1f);
            float[] data = new float[len];
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)SampleRate;
                float env = Mathf.Exp(-t * 3.8f);
                float wave = Mathf.Sin(2f * Mathf.PI * freqHz * t) * 0.65f
                           + Mathf.Sin(2f * Mathf.PI * (freqHz * 2.0f) * t) * 0.25f * Mathf.Exp(-t * 6f)
                           + Mathf.Sin(2f * Mathf.PI * (freqHz * 3.01f) * t) * 0.12f * Mathf.Exp(-t * 9f);
                data[i] = wave * env * 0.4f;
            }
            return BuildClip($"SFX_Chime_{freqHz:F0}", data);
        }

        public static AudioClip CreateSteamLoop()
        {
            int len = SampleRate * 2;
            float[] data = new float[len];
            var rng = new System.Random(42);
            float prev = 0f;
            for (int i = 0; i < len; i++)
            {
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                // Simple low-pass + high-pass hiss
                prev = prev * 0.72f + white * 0.28f;
                data[i] = (white - prev * 0.6f) * 0.10f;
            }
            return BuildClip("SFX_SteamLoop", data);
        }

        public static AudioClip CreateGearLoop()
        {
            int len = SampleRate * 1;
            float[] data = new float[len];
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)SampleRate;
                float pulse = Mathf.Pow(Mathf.Abs(Mathf.Sin(2f * Mathf.PI * 6f * t)), 6f);
                float hum = Mathf.Sin(2f * Mathf.PI * 95f * t) * 0.35f + Mathf.Sin(2f * Mathf.PI * 190f * t) * 0.2f;
                data[i] = hum * (0.25f + 0.75f * pulse) * 0.14f;
            }
            return BuildClip("SFX_GearLoop", data);
        }

        public static AudioClip CreateVictoryChord()
        {
            int len = (int)(SampleRate * 1.4f);
            float[] data = new float[len];
            float[] freqs = { 523.25f, 659.25f, 783.99f, 1046.50f };
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)SampleRate;
                float sum = 0f;
                for (int n = 0; n < freqs.Length; n++)
                {
                    float start = n * 0.09f;
                    if (t < start) continue;
                    float lt = t - start;
                    sum += Mathf.Sin(2f * Mathf.PI * freqs[n] * lt) * Mathf.Exp(-lt * 2.5f);
                }
                data[i] = sum * 0.22f;
            }
            return BuildClip("SFX_Victory", data);
        }

        private static AudioClip BuildClip(string name, float[] data)
        {
            var clip = AudioClip.Create(name, data.Length, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
