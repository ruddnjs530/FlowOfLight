using UnityEngine;

/// <summary>
/// 화면 전역의 빛 입자 필드.
/// 단일 ParticleSystem의 기존 입자를 GetParticles/SetParticles(재사용 버퍼)로 직접 제어한다.
/// 입자는 수명이 끝나지 않으며 화면 밖으로 나가면 반대편으로 이동(wrap)하여 고갈되지 않는다.
/// 위치 적분은 ParticleSystem이 velocity로 처리하고, 이 스크립트는 매 프레임 velocity와 색/크기만 갱신한다.
/// </summary>
[RequireComponent(typeof(ParticleSystem))]
public class ParticleField : MonoBehaviour
{
    const float Lifetime = 100000f;
    const int PaletteSize = 64;

    [Header("References")]
    [SerializeField] InteractionInput input;
    [SerializeField] Camera cam;

    [Header("Population (Play 시작 시 적용)")]
    [SerializeField, Range(200, 10000)] int particleCount = 2000;
    [SerializeField, Tooltip("입자 크기 범위 (월드 단위)")] Vector2 sizeRange = new Vector2(0.05f, 0.16f);
    [SerializeField, Tooltip("화면 경계 바깥 여유. 이 범위를 넘으면 반대편으로 이동")] float wrapMargin = 0.4f;

    [Header("Idle Flow (F01)")]
    [SerializeField, Tooltip("기본 흐름 속도")] float flowSpeed = 0.35f;
    [SerializeField, Tooltip("흐름장 노이즈 크기 (작을수록 큰 물결)")] float noiseScale = 0.16f;
    [SerializeField, Tooltip("흐름장이 시간에 따라 변하는 속도")] float noiseTimeScale = 0.04f;
    [SerializeField, Tooltip("화면 전체의 완만한 흐름 방향")] Vector2 globalDrift = new Vector2(0.06f, 0.015f);
    [SerializeField, Range(0.1f, 5f), Tooltip("교란된 입자가 기본 흐름으로 돌아가는 속도 (1/초)")] float returnRate = 1.1f;
    [SerializeField, Tooltip("입자 최대 속도 (과도한 이동 방지)")] float maxSpeed = 9f;

    [Header("Mouse Move Reaction (F02/F03)")]
    [SerializeField, Tooltip("느리게 움직일 때 영향 반경")] float radiusSlow = 1.3f;
    [SerializeField, Tooltip("빠르게 움직일 때 영향 반경")] float radiusFast = 2.8f;
    [SerializeField, Tooltip("커서 이동 속도를 주변 입자에 전달하는 비율 (1/초)")] float dragStrength = 3.2f;
    [SerializeField, Tooltip("빠른 이동 시 커서 바깥쪽으로 밀어내는 힘")] float pushStrength = 7f;
    [SerializeField, Tooltip("프레임당 마우스로 더해지는 최대 속도 변화량 (급격한 변화 방지)")] float maxMouseDeltaV = 1.5f;

    [Header("Look")]
    [SerializeField, Tooltip("평상시 입자 색상 (청록/파랑/보라)")] Gradient idlePalette = CreateDefaultPalette();
    [SerializeField, Tooltip("빠르게 움직이는(들뜬) 입자의 액센트 색")] Color excitedColor = new Color(1f, 0.88f, 0.62f, 1f);
    [SerializeField, Range(0f, 1f)] float baseAlpha = 0.55f;
    [SerializeField, Range(0f, 1f), Tooltip("개별 입자 반짝임 정도")] float twinkleAmount = 0.45f;
    [SerializeField] float twinkleSpeed = 1.2f;
    [SerializeField, Range(0f, 0.5f), Tooltip("화면 전체의 느린 호흡(밝기 변화) 정도")] float breathAmount = 0.15f;
    [SerializeField, Tooltip("이 초과 속도에서 액센트 색이 최대")] float excitedSpeed = 3.5f;
    [SerializeField, Range(0f, 2f), Tooltip("들뜬 입자의 크기 증가율")] float excitedSizeBoost = 0.7f;

    ParticleSystem ps;
    ParticleSystem.Particle[] buffer;
    readonly Color[] paletteLut = new Color[PaletteSize];

    public int ParticleCount => particleCount;

    void Awake()
    {
        ps = GetComponent<ParticleSystem>();
        if (cam == null) cam = Camera.main;
        ConfigureSystem();
        buffer = new ParticleSystem.Particle[particleCount];
        BuildPaletteLut();
    }

    void OnValidate()
    {
        if (idlePalette != null) BuildPaletteLut();
    }

    void Start()
    {
        SpawnAll();
    }

    void ConfigureSystem()
    {
        var main = ps.main;
        main.loop = true;
        main.playOnAwake = true;
        main.maxParticles = particleCount;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = Lifetime;
        main.startSpeed = 0f;
        main.gravityModifier = 0f;

        var emission = ps.emission;
        emission.enabled = false;
        var shape = ps.shape;
        shape.enabled = false;

        if (!ps.isPlaying) ps.Play();
    }

    void SpawnAll()
    {
        ps.Clear();
        GetBounds(out Vector2 center, out Vector2 half);
        var ep = new ParticleSystem.EmitParams();
        for (int i = 0; i < particleCount; i++)
        {
            ep.position = new Vector3(
                center.x + Random.Range(-half.x, half.x),
                center.y + Random.Range(-half.y, half.y), 0f);
            ep.velocity = Vector3.zero;
            ep.startLifetime = Lifetime;
            ep.startSize = sizeRange.x;
            ep.startColor = new Color(0f, 0f, 0f, 0f); // 첫 Update에서 색이 결정됨
            ps.Emit(ep, 1);
        }
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f || cam == null) return;

        int count = ps.GetParticles(buffer);
        float t = Time.time;
        GetBounds(out Vector2 center, out Vector2 half);
        float minX = center.x - half.x - wrapMargin, maxX = center.x + half.x + wrapMargin;
        float minY = center.y - half.y - wrapMargin, maxY = center.y + half.y + wrapMargin;
        float spanX = maxX - minX, spanY = maxY - minY;

        // 프레임레이트 독립적인 복귀 비율
        float returnLerp = 1f - Mathf.Exp(-returnRate * dt);
        float breath = 1f - breathAmount + breathAmount * Mathf.Sin(t * 0.35f);
        float maxSpeedSqr = maxSpeed * maxSpeed;

        // 마우스 상호작용 값 (프레임마다 한 번만 계산)
        bool mouseActive = input != null && input.IsPointerActive;
        Vector2 mousePos = mouseActive ? input.WorldPosition : Vector2.zero;
        Vector2 mouseVel = mouseActive ? input.Velocity : Vector2.zero;
        float speedN = mouseActive ? input.SpeedNormalized : 0f;
        float radius = Mathf.Lerp(radiusSlow, radiusFast, speedN);
        float radiusSqr = radius * radius;
        float invRadius = 1f / radius;
        float noiseT = t * noiseTimeScale;

        for (int i = 0; i < count; i++)
        {
            ref ParticleSystem.Particle p = ref buffer[i];
            Vector3 pos3 = p.position;
            Vector2 pos = new Vector2(pos3.x, pos3.y);

            // --- 화면 밖 wrap (고갈 방지) ---
            bool wrapped = false;
            if (pos.x < minX) { pos.x += spanX; wrapped = true; }
            else if (pos.x > maxX) { pos.x -= spanX; wrapped = true; }
            if (pos.y < minY) { pos.y += spanY; wrapped = true; }
            else if (pos.y > maxY) { pos.y -= spanY; wrapped = true; }

            Vector3 v3 = p.velocity;
            Vector2 vel = new Vector2(v3.x, v3.y);

            // --- F01: 노이즈 흐름장으로 복귀 ---
            float n = Mathf.PerlinNoise(pos.x * noiseScale + noiseT, pos.y * noiseScale - noiseT * 0.7f);
            float angle = n * Mathf.PI * 4f;
            Vector2 flow = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * flowSpeed + globalDrift;
            vel += (flow - vel) * returnLerp;

            // --- F02/F03: 마우스 이동 반응 ---
            if (mouseActive)
            {
                Vector2 d = pos - mousePos;
                float distSqr = d.sqrMagnitude;
                if (distSqr < radiusSqr && distSqr > 0.0001f)
                {
                    float dist = Mathf.Sqrt(distSqr);
                    float f = 1f - dist * invRadius;
                    f = f * f * (3f - 2f * f); // smoothstep 감쇠
                    Vector2 dv = mouseVel * (dragStrength * f * dt)
                               + d * (pushStrength * speedN * f * dt / dist);
                    // 한 프레임에 너무 큰 변화가 들어가지 않도록 제한
                    float dvSqr = dv.sqrMagnitude;
                    if (dvSqr > maxMouseDeltaV * maxMouseDeltaV) dv *= maxMouseDeltaV / Mathf.Sqrt(dvSqr);
                    vel += dv;
                }
            }

            // --- 속도 제한 ---
            float vSqr = vel.sqrMagnitude;
            if (vSqr > maxSpeedSqr) { vel *= maxSpeed / Mathf.Sqrt(vSqr); vSqr = maxSpeedSqr; }

            // --- 색/크기: 기본 흐름보다 빠른 입자일수록 밝고 따뜻한 색 ---
            uint seed = p.randomSeed;
            float h1 = Hash01(seed, 0x9E3779B1u);
            float h2 = Hash01(seed, 0x85EBCA77u);
            float h3 = Hash01(seed, 0xC2B2AE3Du);

            float excess = Mathf.Sqrt(vSqr) - flowSpeed * 1.5f;
            float ex = Mathf.Clamp01(excess / excitedSpeed);
            ex = ex * ex * (3f - 2f * ex);

            float twinkle = 1f - twinkleAmount + twinkleAmount * Mathf.Sin(t * twinkleSpeed * (0.6f + h2) + h3 * 6.2832f);
            Color c = Color.Lerp(paletteLut[(int)(h1 * (PaletteSize - 1))], excitedColor, ex);
            c.a = Mathf.Clamp01(baseAlpha * twinkle * breath + ex * 0.45f);

            p.startColor = c;
            p.startSize = Mathf.Lerp(sizeRange.x, sizeRange.y, h2 * h2) * (1f + ex * excitedSizeBoost);
            p.velocity = new Vector3(vel.x, vel.y, 0f);
            if (wrapped) p.position = new Vector3(pos.x, pos.y, 0f);
            p.remainingLifetime = Lifetime;
        }

        ps.SetParticles(buffer, count);
    }

    void GetBounds(out Vector2 center, out Vector2 half)
    {
        Vector3 c = cam.transform.position;
        center = new Vector2(c.x, c.y);
        float h = cam.orthographicSize;
        half = new Vector2(h * cam.aspect, h);
    }

    void BuildPaletteLut()
    {
        for (int i = 0; i < PaletteSize; i++)
            paletteLut[i] = idlePalette.Evaluate(i / (float)(PaletteSize - 1));
    }

    static float Hash01(uint seed, uint salt)
    {
        uint h = (seed ^ salt) * 2654435761u;
        h ^= h >> 15;
        h *= 2246822519u;
        h ^= h >> 13;
        return (h & 0x00FFFFFFu) / 16777216f;
    }

    static Gradient CreateDefaultPalette()
    {
        var g = new Gradient();
        g.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.20f, 0.95f, 0.90f), 0f),   // 청록
                new GradientColorKey(new Color(0.25f, 0.55f, 1.00f), 0.45f), // 푸른색
                new GradientColorKey(new Color(0.62f, 0.38f, 1.00f), 1f),   // 보라
            },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
        return g;
    }
}
