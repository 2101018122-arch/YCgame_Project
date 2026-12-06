using System.Collections.Generic;
using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 程序化打击反馈：火花粒子、白光环、点光闪烁。全部运行时生成，不依赖任何贴图素材。
    /// </summary>
    public sealed class DuelFx : MonoBehaviour
    {
        public DuelGame game;
        public Transform viewCamera;
        public Color sparkColor = new Color(1f, 0.86f, 0.55f);

        sealed class Ring
        {
            public Transform Transform;
            public Material Material;
            public float Age;
            public float Life;
            public float StartScale;
            public float EndScale;
        }

        readonly List<Ring> rings = new List<Ring>();
        readonly List<Light> lights = new List<Light>();

        ParticleSystem sparks;
        Transform ringRoot;
        Texture2D ringTexture;
        Shader additiveShader;

        /// <summary>
        /// 特效材质用的 shader。
        /// ★ 不能只在 Awake 里取一次：进 Play 的瞬间有可能还取不到（取到 null），
        ///   之后所有特效都会抛异常，把调用方的判定结算一起中断。
        ///   所以这里做惰性获取 + 多个候选兜底。
        /// </summary>
        Shader AdditiveShader
        {
            get
            {
                if (additiveShader != null) return additiveShader;

                additiveShader = Shader.Find("Sprites/Default");
                if (additiveShader == null) additiveShader = Shader.Find("Particles/Standard Unlit");
                if (additiveShader == null) additiveShader = Shader.Find("Unlit/Transparent");
                if (additiveShader == null) additiveShader = Shader.Find("Legacy Shaders/Particles/Additive");
                if (additiveShader == null) additiveShader = Shader.Find("UI/Default");
                return additiveShader;
            }
        }

        void Awake()
        {
            ringTexture = MakeRingTexture(64);
            ringRoot = new GameObject("FX_Rings").transform;
            ringRoot.SetParent(transform, false);
            CreateSparkSystem();
        }

        // ---------------- 对外 ----------------
        public void Clash(Vector3 position, char direction)
        {
            EmitSparks(position, 22, direction, 1.35f);
            SpawnRing(position, 0.18f, 1.5f, new Color(1f, 0.94f, 0.72f, 0.95f), 0.34f);
            FlashLight(position, new Color(1f, 0.85f, 0.55f), 2.6f);
        }

        public void Parry(Vector3 position, char direction)
        {
            EmitSparks(position, 14, direction, 1f);
            SpawnRing(position, 0.14f, 1.1f, new Color(0.82f, 0.92f, 1f, 0.9f), 0.30f);
            FlashLight(position, new Color(0.75f, 0.88f, 1f), 1.9f);
        }

        public void EnemyHit(bool crit)
        {
            Camera cam = viewCamera != null ? viewCamera.GetComponent<Camera>() : Camera.main;
            Vector3 pos = cam != null
                ? cam.transform.position + cam.transform.forward * 2.6f + cam.transform.up * 0.9f
                : transform.position;

            EmitSparks(pos, crit ? 18 : 10, 'R', 1f);
            FlashLight(pos, new Color(1f, 0.55f, 0.45f), 1.6f);
        }

        public void PlayerHurt()
        {
            ShakeRing();
        }

        void ShakeRing()
        {
            Camera cam = viewCamera != null ? viewCamera.GetComponent<Camera>() : Camera.main;
            if (cam == null) return;
            Vector3 pos = cam.transform.position + cam.transform.forward * 0.6f;
            SpawnRing(pos, 0.5f, 1.9f, new Color(1f, 0.3f, 0.3f, 0.55f), 0.25f);
        }

        // ---------------- 内部 ----------------
        void EmitSparks(Vector3 position, int count, char direction, float power)
        {
            if (sparks == null) return;

            float side = direction == 'L' ? -1f : 1f;
            sparks.transform.position = position;
            sparks.transform.rotation = Quaternion.Euler(0f, 0f, side * 18f);

            ParticleSystem.EmitParams emit = new ParticleSystem.EmitParams();
            for (int i = 0; i < count; i++)
            {
                emit.position = position;
                emit.velocity = new Vector3(
                    side * Random.Range(2.5f, 8f) * power,
                    Random.Range(1.5f, 7.5f) * power,
                    Random.Range(-4f, 4f));
                emit.startLifetime = Random.Range(0.18f, 0.42f);
                emit.startSize = Random.Range(0.018f, 0.06f);
                emit.startColor = Color.Lerp(sparkColor, Color.white, Random.value * 0.6f);
                sparks.Emit(emit, 1);
            }
        }

        void SpawnRing(Vector3 position, float startScale, float endScale, Color color, float life)
        {
            // 拿不到 shader 就静默跳过：特效绝不能把判定结算带崩
            Shader shader = AdditiveShader;
            if (shader == null) return;

            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "Ring";
            Destroy(quad.GetComponent<Collider>());
            quad.transform.SetParent(ringRoot, false);
            quad.transform.position = position;

            Material mat = new Material(shader);
            mat.mainTexture = ringTexture;
            mat.color = color;
            mat.renderQueue = 3000;

            quad.GetComponent<MeshRenderer>().sharedMaterial = mat;

            rings.Add(new Ring
            {
                Transform = quad.transform,
                Material = mat,
                Age = 0f,
                Life = life,
                StartScale = startScale,
                EndScale = endScale
            });
        }

        void FlashLight(Vector3 position, Color color, float intensity)
        {
            GameObject go = new GameObject("FX_Light");
            go.transform.SetParent(transform, false);
            go.transform.position = position + Vector3.back * 0.2f;

            Light light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.intensity = intensity;
            light.range = 7f;
            lights.Add(light);
        }

        void Update()
        {
            Camera cam = viewCamera != null ? viewCamera.GetComponent<Camera>() : Camera.main;
            float dt = Time.deltaTime;

            for (int i = rings.Count - 1; i >= 0; i--)
            {
                Ring ring = rings[i];
                ring.Age += dt;
                float k = Mathf.Clamp01(ring.Age / ring.Life);

                float scale = Mathf.Lerp(ring.StartScale, ring.EndScale, 1f - Mathf.Pow(1f - k, 2f));
                ring.Transform.localScale = Vector3.one * scale;

                Color c = ring.Material.color;
                c.a = (1f - k) * (1f - k);
                ring.Material.color = c;

                if (cam != null)
                {
                    ring.Transform.rotation = Quaternion.LookRotation(ring.Transform.position - cam.transform.position);
                }

                if (k >= 1f)
                {
                    Destroy(ring.Transform.gameObject);
                    Destroy(ring.Material);
                    rings.RemoveAt(i);
                }
            }

            for (int i = lights.Count - 1; i >= 0; i--)
            {
                Light light = lights[i];
                if (light == null)
                {
                    lights.RemoveAt(i);
                    continue;
                }

                light.intensity = Mathf.MoveTowards(light.intensity, 0f, dt * 26f);
                if (light.intensity <= 0.02f)
                {
                    Destroy(light.gameObject);
                    lights.RemoveAt(i);
                }
            }
        }

        void CreateSparkSystem()
        {
            GameObject go = new GameObject("FX_Sparks");
            go.transform.SetParent(transform, false);

            sparks = go.AddComponent<ParticleSystem>();
            sparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = sparks.main;
            main.loop = false;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSpeed = 0f;
            main.startLifetime = 0.3f;
            main.startSize = 0.04f;
            main.maxParticles = 220;
            main.gravityModifier = 1.5f;

            ParticleSystem.EmissionModule emission = sparks.emission;
            emission.enabled = false;

            ParticleSystem.ShapeModule shape = sparks.shape;
            shape.enabled = false;

            ParticleSystem.ColorOverLifetimeModule colorOverLife = sparks.colorOverLifetime;
            colorOverLife.enabled = true;
            Gradient gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(sparkColor, 0.4f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.9f, 0.35f), new GradientAlphaKey(0f, 1f) });
            colorOverLife.color = gradient;

            ParticleSystem.SizeOverLifetimeModule sizeOverLife = sparks.sizeOverLifetime;
            sizeOverLife.enabled = true;
            sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.15f));

            // 拿不到 shader 就不建粒子系统（调用方 EmitSparks 有 null 保护）
            Shader particleShader = AdditiveShader;
            if (particleShader == null) return;

            Material particleMaterial = new Material(particleShader);
            particleMaterial.mainTexture = MakeDotTexture(32);
            particleMaterial.renderQueue = 3001;

            ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.material = particleMaterial;
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
        }

        static Texture2D MakeDotTexture(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size * 2f - 1f;
                    float dy = (y + 0.5f) / size * 2f - 1f;
                    float distance = Mathf.Sqrt(dx * dx + dy * dy);
                    float alpha = Mathf.Clamp01(1f - distance);
                    alpha = alpha * alpha;
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }

            tex.Apply();
            return tex;
        }

        static Texture2D MakeRingTexture(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size * 2f - 1f;
                    float dy = (y + 0.5f) / size * 2f - 1f;
                    float distance = Mathf.Sqrt(dx * dx + dy * dy);
                    float band = Mathf.Abs(distance - 0.78f);
                    float alpha = Mathf.Clamp01(1f - band / 0.12f);
                    alpha *= alpha;
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }

            tex.Apply();
            return tex;
        }
    }
}
