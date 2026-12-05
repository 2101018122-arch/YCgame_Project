using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 程序合成音效：不引入任何音频素材，运行时用 PCM 直接算出波形。
    /// 目前有「弹刀」与「敌人受击」两个音，接住（格挡/闪避）复用弹刀音并降低音量。
    /// </summary>
    public sealed class DuelAudio : MonoBehaviour
    {
        public DuelGame game;

        [Header("音量")]
        [Range(0f, 1f)] public float clashVolume = 0.62f;
        [Range(0f, 1f)] public float deflectVolume = 0.42f;
        [Range(0f, 1f)] public float enemyHitVolume = 0.80f;

        const int SampleRate = 44100;

        AudioSource source;
        AudioClip clashClip;
        AudioClip enemyHitClip;

        void Awake()
        {
            source = gameObject.GetComponent<AudioSource>();
            if (source == null) source = gameObject.AddComponent<AudioSource>();

            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.loop = false;
            source.volume = 1f;

            clashClip = BuildClash();
            enemyHitClip = BuildEnemyHit();
        }

        /// <summary>弹刀：拼刀成功时的金属撞击。</summary>
        public void PlayClash(float volumeScale = 1f)
        {
            if (source == null || clashClip == null) return;
            source.pitch = Random.Range(0.96f, 1.05f);
            source.PlayOneShot(clashClip, clashVolume * Mathf.Clamp01(volumeScale));
        }

        /// <summary>接住（格挡 / 闪避）：同一个弹刀音，音量更轻、音高更高。</summary>
        public void PlayDeflect()
        {
            if (source == null || clashClip == null) return;
            source.pitch = Random.Range(1.08f, 1.18f);
            source.PlayOneShot(clashClip, deflectVolume);
        }

        /// <summary>敌人受击：低频闷响 + 护甲碎裂噪声。</summary>
        public void PlayEnemyHit(bool crit)
        {
            if (source == null || enemyHitClip == null) return;
            source.pitch = Random.Range(0.92f, 1.04f);
            source.PlayOneShot(enemyHitClip, enemyHitVolume * (crit ? 1f : 0.8f));
        }

        // ---------------- 波形合成 ----------------

        /// <summary>弹刀：5 组非谐波正弦 + 短促高频冲击，指数衰减。</summary>
        static AudioClip BuildClash()
        {
            const float duration = 0.55f;
            int length = Mathf.CeilToInt(duration * SampleRate);
            float[] data = new float[length];

            float[] freqs = { 1180f, 1770f, 2410f, 3170f, 4230f };
            float[] amps = { 0.90f, 0.62f, 0.48f, 0.32f, 0.20f };
            float[] decay = { 18f, 24f, 30f, 40f, 58f };

            System.Random rng = new System.Random(20261205);
            float previousNoise = 0f;

            for (int i = 0; i < length; i++)
            {
                float t = i / (float)SampleRate;
                float value = 0f;

                for (int k = 0; k < freqs.Length; k++)
                {
                    value += Mathf.Sin(2f * Mathf.PI * freqs[k] * t) * amps[k] * Mathf.Exp(-decay[k] * t);
                }

                // 拍频造成的金属颤动
                value *= 1f + 0.18f * Mathf.Sin(2f * Mathf.PI * 9f * t);

                // 极短的高频冲击（"叮" 的起手）
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                float highPass = noise - previousNoise;
                previousNoise = noise;
                value += highPass * 0.55f * Mathf.Exp(-t * 90f);

                value *= Mathf.Exp(-t * 3.2f);
                data[i] = value;
            }

            Normalize(data, 0.88f);
            return MakeClip("SFX_Clash", data);
        }

        /// <summary>受击：低频下滑闷响 + 低通噪声 + 钝器敲击的短促咔声。</summary>
        static AudioClip BuildEnemyHit()
        {
            const float duration = 0.40f;
            int length = Mathf.CeilToInt(duration * SampleRate);
            float[] data = new float[length];

            System.Random rng = new System.Random(777001);
            float lowPass = 0f;

            for (int i = 0; i < length; i++)
            {
                float t = i / (float)SampleRate;

                // 音高从 120Hz 下坠到 58Hz，做出"闷"的撞击感
                float freq = Mathf.Lerp(120f, 58f, Mathf.Clamp01(t / 0.18f));
                float body = Mathf.Sin(2f * Mathf.PI * freq * t) * Mathf.Exp(-t * 9f);

                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                lowPass += 0.14f * (noise - lowPass);
                float crunch = lowPass * Mathf.Exp(-t * 26f) * 1.6f;

                float click = noise * Mathf.Exp(-t * 160f) * 0.35f;

                data[i] = body * 0.85f + crunch * 0.6f + click;
            }

            Normalize(data, 0.86f);
            return MakeClip("SFX_EnemyHit", data);
        }

        static void Normalize(float[] data, float peak)
        {
            float max = 0f;
            for (int i = 0; i < data.Length; i++)
            {
                float abs = Mathf.Abs(data[i]);
                if (abs > max) max = abs;
            }

            if (max < 0.0001f) return;

            float scale = peak / max;
            for (int i = 0; i < data.Length; i++)
            {
                data[i] = Mathf.Clamp(data[i] * scale, -1f, 1f);
            }
        }

        static AudioClip MakeClip(string name, float[] data)
        {
            AudioClip clip = AudioClip.Create(name, data.Length, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
