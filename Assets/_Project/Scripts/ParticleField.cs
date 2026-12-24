using UnityEngine;

/// <summary>
/// 화면 전역의 빛 입자 필드.
/// 단일 ParticleSystem의 기존 입자를 GetParticles/SetParticles(재사용 버퍼)로 직접 제어한다.
/// 입자는 수명이 끝나지 않으며 화면 밖으로 나가면 반대편으로 이동(wrap)하여 고갈되지 않는다.
/// 위치 적분은 ParticleSystem이 velocity로 처리하고, 이 스크립트는 매 프레임 velocity와 색/크기만 갱신한다.
/// </summary>
[RequireComponent(typeof(ParticleSystem))]
[DefaultExecutionOrder(-50)] // InteractionInput(-100) 다음, EffectController(0) 이전
public class ParticleField : MonoBehaviour
{
    static readonly int ColorId = Shader.PropertyToID("_Color");
    const float Lifetime = 100000f;
    const int PaletteSize = 64;
    public const int MaxWaves = 4;
    const int GridX = 16, GridY = 9;   // 밀도 격자 (화면 전체를 나눈 칸 수)
    const float NoiseEps = 0.05f;      // 노이즈 기울기를 재는 간격

    /// <summary>클릭 파동 하나. 반경이 커지며 링이 '이번 프레임에 지나간' 입자에만 한 번 힘을 준다.</summary>
    struct Wave
    {
        public bool active;
        public Vector2 center;
        public float radius;     // 이번 프레임 링 반경
        public float prevRadius; // 지난 프레임 링 반경
        public float strength;   // 이번 프레임 충격량 (반경이 커질수록 약해짐)
    }

    /// <summary>입자를 빛나게 하는 링 하나 (클릭 파동과 확산 링 공용).</summary>
    struct GlowFront
    {
        public Vector2 center;
        public float inner;  // 지난 프레임 링 반경
        public float outer;  // 이번 프레임 링 반경
        public float amount; // 링에 닿은 입자의 발광량 (0~1)
    }

    [Header("References")]
    [SerializeField] InteractionInput input;
    [SerializeField] Camera cam;

    [Header("Population (Play 시작 시 적용)")]
    [SerializeField, Range(200, 10000)] int particleCount = 2000;
    [SerializeField, Tooltip("입자 크기 범위 (월드 단위)")] Vector2 sizeRange = new Vector2(0.055f, 0.21f);
    [SerializeField, Tooltip("화면 경계 바깥 여유. 이 범위를 넘으면 반대편으로 이동")] float wrapMargin = 0.4f;

    [Header("Idle Flow (F01)")]
    [SerializeField, Tooltip("기본 흐름 속도")] float flowSpeed = 0.2f;
    [SerializeField, Tooltip("흐름장 노이즈 크기 (작을수록 큰 물결)")] float noiseScale = 0.16f;
    [SerializeField, Tooltip("흐름장이 시간에 따라 변하는 속도")] float noiseTimeScale = 0.04f;
    [SerializeField, Tooltip("화면 전체의 완만한 흐름 방향")] Vector2 globalDrift = new Vector2(0.06f, 0.015f);
    [SerializeField, Range(0.1f, 5f), Tooltip("교란된 입자가 기본 흐름으로 돌아가는 속도 (1/초)")] float returnRate = 1.1f;
    [SerializeField, Tooltip("입자 최대 속도 (과도한 이동 방지)")] float maxSpeed = 9f;

    [Header("Depth (V04: x = 가장 먼 입자, y = 가장 가까운 입자. 둘 다 1이면 끔)")]
    [SerializeField, Tooltip("깊이에 따른 평소 밝기 배율. 크기는 sizeRange를 따른다")] Vector2 depthBrightness = new Vector2(0.4f, 1.35f);
    [SerializeField, Tooltip("깊이에 따른 기본 흐름 속도 배율")] Vector2 depthFlow = new Vector2(0.4f, 1.5f);

    [Header("Even Spread (뭉친 입자를 고르게 되돌림)")]
    [SerializeField, Range(0f, 3f), Tooltip("붐비는 곳에서 한산한 곳으로 밀어 주는 세기. 0이면 끔")] float spreadStrength = 1.2f;
    [SerializeField, Range(0f, 3f), Tooltip("흩어지는 속도의 상한")] float spreadMaxSpeed = 1.2f;

    [Header("Mouse Move Reaction (F02/F03)")]
    [SerializeField, Tooltip("느리게 움직일 때 영향 반경")] float radiusSlow = 1.3f;
    [SerializeField, Tooltip("빠르게 움직일 때 영향 반경")] float radiusFast = 2.8f;
    [SerializeField, Tooltip("커서 이동 속도를 주변 입자에 전달하는 비율 (1/초)")] float dragStrength = 3.2f;
    [SerializeField, Tooltip("빠른 이동 시 커서 바깥쪽으로 밀어내는 힘")] float pushStrength = 7f;
    [SerializeField, Tooltip("프레임당 마우스로 더해지는 최대 속도 변화량 (급격한 변화 방지)")] float maxMouseDeltaV = 1.5f;

    [Header("Click Wave (F04)")]
    [SerializeField, Tooltip("파동 링이 퍼지는 속도 (월드 단위/초). 파동 충격량보다 커야 같은 입자를 두 번 밀지 않는다")]
    float waveSpeed = 7f;
    [SerializeField, Tooltip("파동이 사라지는 최대 반경")] float waveMaxRadius = 7f;
    [SerializeField, Tooltip("링이 지나갈 때 입자에 주는 바깥 방향 속도 (중심 근처 최대, 멀수록 감소)")]
    float waveImpulse = 4.5f;

    [Header("Hold Gather (F05)")]
    [SerializeField, Tooltip("응집 시작 시 끌어당기는 범위")] float gatherRadiusMin = 1.6f;
    [SerializeField, Tooltip("에너지 최대일 때 끌어당기는 범위")] float gatherRadiusMax = 3.4f;
    [SerializeField, Tooltip("이 반경 안쪽에서는 당기는 힘이 줄어 한 점으로 뭉개지지 않는다")] float coreRadius = 0.6f;
    [SerializeField, Tooltip("커서를 향해 모여드는 목표 속도")] float gatherSpeed = 3.2f;
    [SerializeField, Range(0.5f, 10f), Tooltip("목표 속도에 얼마나 빨리 맞춰지는지 (1/초)")] float gatherResponse = 4f;
    [SerializeField, Tooltip("응집된 입자의 색 (에너지가 쌓인 느낌)")] Color chargedColor = new Color(0.85f, 0.95f, 1f, 1f);

    [Header("Release Burst (F06)")]
    [SerializeField, Tooltip("응집 범위 대비 확산 범위 배율")] float burstRadiusScale = 1.25f;
    [SerializeField, Tooltip("확산 시 바깥으로 튕겨 나가는 속도 (maxSpeed로 제한됨)")] float burstImpulse = 7.5f;
    [SerializeField, Range(0f, 1f), Tooltip("에너지가 거의 없을 때의 최소 확산 세기")] float burstMinStrength = 0.35f;
    [SerializeField, Range(0.2f, 3f), Tooltip("확산 링이 끝까지 퍼지는 시간(초)")] float burstRingDuration = 0.8f;
    [SerializeField, Tooltip("확산 범위 대비 링 최종 반경 배율")] float burstRingScale = 2f;

    [Header("Wave Glow (V03: 링에 닿은 입자가 차례로 발광)")]
    [SerializeField, Tooltip("발광 색 (청백색)")] Color waveGlowColor = new Color(0.72f, 0.95f, 1f, 1f);
    [SerializeField, Range(0f, 1f), Tooltip("0이면 입자 고유의 색으로, 1이면 모두 청백색으로 빛난다")] float waveGlowTint = 0.6f;
    [SerializeField, Range(0f, 6f), Tooltip("발광 시 더해지는 밝기. 1이 평소 입자의 최대 밝기이며, 1을 넘으면 Bloom으로 번진다")] float waveGlowPower = 2.5f;
    [SerializeField, Range(0f, 1f), Tooltip("확산 링의 발광 비율. 입자가 모인 곳이라 파동보다 약하게 해 백색화를 막는다")] float burstGlowScale = 0.6f;
    [SerializeField, Range(0f, 2f), Tooltip("발광 시 크기 증가율")] float waveGlowSizeBoost = 0.7f;
    [SerializeField, Range(0.1f, 4f), Tooltip("원래 색과 밝기로 거의 돌아오는 데 걸리는 시간(초)")] float waveGlowFadeTime = 1.2f;
    [SerializeField, Range(0.05f, 1.5f), Tooltip("링이 닿기 직전 서서히 밝아지는 거리")] float waveGlowLead = 0.4f;

    [Header("Look")]
    [SerializeField, Tooltip("평상시 입자 색상 (청록/파랑/보라)")] Gradient idlePalette = CreateDefaultPalette();
    [SerializeField, Tooltip("빠르게 움직이는(들뜬) 입자의 액센트 색")] Color excitedColor = new Color(1f, 0.88f, 0.62f, 1f);
    [SerializeField, Range(0f, 1f)] float baseAlpha = 0.55f;
    [SerializeField, Range(0f, 1f), Tooltip("개별 입자 반짝임 정도")] float twinkleAmount = 0.45f;
    [SerializeField] float twinkleSpeed = 1.2f;
    [SerializeField, Range(0f, 0.5f), Tooltip("화면 전체의 느린 호흡(밝기 변화) 정도")] float breathAmount = 0.15f;
    [SerializeField, Tooltip("이 속도보다 빨라지면 액센트 색이 나타나기 시작")] float excitedThreshold = 0.525f;
    [SerializeField, Tooltip("이 초과 속도에서 액센트 색이 최대")] float excitedSpeed = 3.5f;
    [SerializeField, Range(0f, 2f), Tooltip("들뜬 입자의 크기 증가율")] float excitedSizeBoost = 0.7f;

    ParticleSystem ps;
    ParticleSystem.Particle[] buffer;
    ParticleSystemRenderer psRenderer;
    MaterialPropertyBlock mpb;
    float brightnessScale = -1f; // 현재 렌더러에 적용된 밝기 배율
    readonly Color[] paletteLut = new Color[PaletteSize];
    readonly Wave[] waves = new Wave[MaxWaves];
    readonly float[] density = new float[GridX * GridY];
    readonly Vector2[] spreadField = new Vector2[GridX * GridY];
    float spreadWeight = 1f; // 홀드 중에는 0으로 줄여 응집을 방해하지 않는다
    float curlScale = 1f;

    // 입자는 죽지 않으므로 배열 순서가 유지된다 → 번호로 입자별 상태를 기억할 수 있다
    float[] glow;     // 링이 남긴 발광 (0~1, 시간이 지나면 0으로)
    float[] waveTint; // 파동으로 빨라진 입자가 금색 대신 청백색을 띠는 정도 (0~1)
    readonly GlowFront[] fronts = new GlowFront[MaxWaves + 1]; // 파동 + 확산 링
    int frontCount;

    float burstRingAge = -1f; // 음수면 확산 링 없음
    float burstRingRadius;

    public int ParticleCount => particleCount;
    public float WaveMaxRadius => waveMaxRadius;

    Vector2 burstCenter;
    float burstRadius;

    // EffectController가 같은 프레임에 읽는 확산 정보
    public bool BurstThisFrame { get; private set; }
    public float BurstStrength { get; private set; }
    /// <summary>현재 응집 범위 (홀드 중이 아니면 0).</summary>
    public float CurrentGatherRadius { get; private set; }

    /// <summary>파동 링 시각 효과용. fade는 1(시작)→0(소멸).</summary>
    public bool TryGetWave(int index, out Vector2 center, out float radius, out float fade)
    {
        Wave w = waves[index];
        center = w.center;
        radius = w.radius;
        fade = w.active ? Mathf.Clamp01(1f - w.radius / waveMaxRadius) : 0f;
        return w.active;
    }

    /// <summary>확산 링 시각 효과용. fade는 1(시작)→0(소멸).</summary>
    public bool TryGetBurstRing(out Vector2 center, out float radius, out float fade)
    {
        center = burstCenter;
        radius = burstRingRadius;
        fade = burstRingAge >= 0f ? 1f - burstRingAge / burstRingDuration : 0f;
        return burstRingAge >= 0f;
    }

    void Awake()
    {
        ps = GetComponent<ParticleSystem>();
        psRenderer = GetComponent<ParticleSystemRenderer>();
        mpb = new MaterialPropertyBlock();
        if (cam == null) cam = Camera.main;
        ConfigureSystem();
        buffer = new ParticleSystem.Particle[particleCount];
        glow = new float[particleCount];
        waveTint = new float[particleCount];
        BuildPaletteLut();
        curlScale = ComputeCurlScale();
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
        System.Array.Clear(glow, 0, glow.Length);
        System.Array.Clear(waveTint, 0, waveTint.Length);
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
        BurstThisFrame = false;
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

        // --- F04: 파동 생성/진행 ---
        if (mouseActive && input.ShortClickThisFrame) SpawnWave(mousePos);
        bool anyWave = UpdateWaves(dt);

        // --- F05: 응집 (홀드 중) ---
        bool holding = mouseActive && input.State == InteractionInput.PressState.Holding;
        float charge = holding ? Smooth01(input.HoldCharge) : 0f;
        float gatherRadius = holding ? Mathf.Lerp(gatherRadiusMin, gatherRadiusMax, charge) : 0f;
        float gatherRadiusSqr = gatherRadius * gatherRadius;
        float gatherGain = gatherResponse * Mathf.Lerp(0.35f, 1f, charge) * dt;
        CurrentGatherRadius = gatherRadius;
        // 홀드 중 빠르게 움직여도 모인 입자가 흩어지지 않도록 밀어내기를 약화
        float pushScale = holding ? 0.2f : 1f;

        // --- 고른 분포로 복귀: 칸별 밀도를 세어 한산한 쪽을 향하는 속도를 만든다 ---
        spreadWeight = Mathf.MoveTowards(spreadWeight, holding ? 0f : 1f, dt / (holding ? 0.3f : 1f));
        bool spreading = spreadWeight > 0f && spreadStrength > 0f;
        float cellsPerX = GridX / spanX, cellsPerY = GridY / spanY;
        if (spreading) BuildSpreadField(count, minX, minY, cellsPerX, cellsPerY);

        // --- F06: 확산 (홀드 해제 순간 한 번) ---
        BurstThisFrame = mouseActive && input.HoldReleasedThisFrame;
        float burstRadiusSqr = 0f, burstSpeed = 0f;
        if (BurstThisFrame)
        {
            float rc = Smooth01(input.ReleaseCharge);
            burstRadius = Mathf.Lerp(gatherRadiusMin, gatherRadiusMax, rc) * burstRadiusScale;
            burstRadiusSqr = burstRadius * burstRadius;
            burstSpeed = burstImpulse * Mathf.Lerp(burstMinStrength, 1f, rc);
            burstCenter = mousePos;
            BurstStrength = Mathf.Lerp(burstMinStrength, 1f, rc);
            burstRingAge = 0f;
            burstRingRadius = 0f;
        }

        // --- V03: 이번 프레임에 입자를 빛나게 할 링 모으기 ---
        CollectGlowFronts(dt);
        ApplyBrightnessScale(1f + waveGlowPower);
        float invBrightness = 1f / brightnessScale;
        float glowDecay = Mathf.Exp(-3f / waveGlowFadeTime * dt); // waveGlowFadeTime 뒤 약 5%만 남는다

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

            // 입자마다 고정된 난수 (randomSeed 기반, 상태 저장 없음)
            uint seed = p.randomSeed;
            float h1 = Hash01(seed, 0x9E3779B1u);
            float h2 = Hash01(seed, 0x85EBCA77u); // 깊이 (0 = 멀리, 1 = 가까이). 크기, 밝기, 흐름 속도를 함께 정한다
            float h3 = Hash01(seed, 0xC2B2AE3Du);

            // --- F01: 노이즈 흐름장으로 복귀 ---
            // 노이즈 기울기를 90도 돌린 방향(curl)으로 흐른다 → 한곳으로 모여드는 지점이 생기지 않는다
            Vector2 flow = NoiseCurl(pos.x * noiseScale + noiseT, pos.y * noiseScale - noiseT * 0.7f)
                         * (curlScale * flowSpeed) + globalDrift;
            flow *= Mathf.Lerp(depthFlow.x, depthFlow.y, h2);
            if (spreading)
                flow += SampleSpread((pos.x - minX) * cellsPerX, (pos.y - minY) * cellsPerY) * spreadWeight;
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
                               + d * (pushStrength * pushScale * speedN * f * dt / dist);
                    // 한 프레임에 너무 큰 변화가 들어가지 않도록 제한
                    float dvSqr = dv.sqrMagnitude;
                    if (dvSqr > maxMouseDeltaV * maxMouseDeltaV) dv *= maxMouseDeltaV / Mathf.Sqrt(dvSqr);
                    vel += dv;
                    // 빠르게 휘저으면 다시 금색 액센트를 띤다
                    if (waveTint[i] > 0f) waveTint[i] = Mathf.Max(0f, waveTint[i] - dv.magnitude * speedN);
                }
            }

            // --- F04: 파동 링이 이번 프레임에 지나간 입자만 바깥으로 한 번 밀기 ---
            if (anyWave)
            {
                for (int w = 0; w < MaxWaves; w++)
                {
                    if (!waves[w].active) continue;
                    Vector2 dw = pos - waves[w].center;
                    float dwSqr = dw.sqrMagnitude;
                    float r0 = waves[w].prevRadius, r1 = waves[w].radius;
                    // 지난 프레임 링 안쪽(이미 맞음) 또는 이번 링 바깥(아직 안 옴)이면 건너뜀
                    if (dwSqr <= r0 * r0 || dwSqr > r1 * r1) continue;
                    vel += OutwardDir(dw, dwSqr, h1) * waves[w].strength;
                }
            }

            // --- F05: 응집 — 커서를 향한 목표 속도로 점점 맞춘다 ---
            float energy = 0f;
            if (holding)
            {
                Vector2 toC = mousePos - pos;
                float dSqr = toC.sqrMagnitude;
                if (dSqr < gatherRadiusSqr)
                {
                    float dist = Mathf.Sqrt(dSqr);
                    float f = Smooth01(1f - dist / gatherRadius);              // 가까울수록 1
                    float pull = Mathf.Clamp01((dist - coreRadius * 0.5f) / coreRadius); // 중심부에서는 0
                    Vector2 desired = dist > 0.0001f ? toC * (gatherSpeed * pull / dist) : Vector2.zero;
                    float k = 1f - Mathf.Exp(-gatherGain * f);
                    vel += (desired - vel) * k;
                    energy = f * charge;
                }
            }

            // --- F06: 확산 — 해제 순간 범위 안 입자를 바깥으로 튕김 ---
            if (BurstThisFrame)
            {
                Vector2 db = pos - burstCenter;
                float dbSqr = db.sqrMagnitude;
                if (dbSqr < burstRadiusSqr)
                {
                    float f = 1f - Mathf.Sqrt(dbSqr) / burstRadius;
                    float s = burstSpeed * (0.4f + 0.6f * f) * (0.8f + 0.4f * h3); // 중심일수록 강하게 + 개체 차이
                    vel = vel * 0.25f + OutwardDir(db, dbSqr, h1) * s;
                    waveTint[i] = 1f;
                }
            }

            // --- 속도 제한 ---
            float vSqr = vel.sqrMagnitude;
            if (vSqr > maxSpeedSqr) { vel *= maxSpeed / Mathf.Sqrt(vSqr); vSqr = maxSpeedSqr; }

            // --- V03: 링에 닿은 입자 발광 ---
            float g = glow[i] * glowDecay;
            for (int k = 0; k < frontCount; k++)
            {
                float hit = FrontGlow(in fronts[k], pos);
                if (hit > g) g = hit;
            }
            if (g < 0.001f) g = 0f;
            glow[i] = g;

            // --- 색/크기: 기본 흐름보다 빠른 입자일수록 밝게. 마우스로 빨라지면 금색, 파동으로 빨라지면 청백색 ---
            float excess = Mathf.Sqrt(vSqr) - excitedThreshold;
            float ex = Mathf.Clamp01(excess / excitedSpeed);
            ex = ex * ex * (3f - 2f * ex);

            float twinkle = 1f - twinkleAmount + twinkleAmount * Mathf.Sin(t * twinkleSpeed * (0.6f + h2) + h3 * 6.2832f);
            Color c = Color.Lerp(paletteLut[(int)(h1 * (PaletteSize - 1))], chargedColor, energy * 0.6f);
            // 느려져 액센트가 사라진 뒤에 되돌리므로 색이 튀지 않는다
            float tint = ex > 0f || g > 0f ? Mathf.Max(waveTint[i], g) : 0f;
            waveTint[i] = tint;
            Color glowColor = Color.Lerp(paletteLut[(int)(h1 * (PaletteSize - 1))], waveGlowColor, waveGlowTint);
            c = Color.Lerp(c, Color.Lerp(excitedColor, glowColor, tint), ex);
            c = Color.Lerp(c, glowColor, g);
            float brightness = Mathf.Clamp01(baseAlpha * twinkle * breath * Mathf.Lerp(depthBrightness.x, depthBrightness.y, h2) + ex * 0.45f + energy * 0.15f) + g * waveGlowPower;
            c.a = brightness * invBrightness; // 렌더러에서 다시 brightnessScale이 곱해진다

            p.startColor = c;
            p.startSize = Mathf.Lerp(sizeRange.x, sizeRange.y, h2 * h2) * (1f + Mathf.Max(ex * excitedSizeBoost, g * waveGlowSizeBoost) + energy * 0.3f);
            p.velocity = new Vector3(vel.x, vel.y, 0f);
            if (wrapped) p.position = new Vector3(pos.x, pos.y, 0f);
            p.remainingLifetime = Lifetime;
        }

        ps.SetParticles(buffer, count);
    }

    /// <summary>노이즈를 높이 지도로 보고 등고선을 따라가는 방향.</summary>
    static Vector2 NoiseCurl(float x, float y)
    {
        float n = Mathf.PerlinNoise(x, y);
        float dx = Mathf.PerlinNoise(x + NoiseEps, y) - n;
        float dy = Mathf.PerlinNoise(x, y + NoiseEps) - n;
        return new Vector2(dy, -dx);
    }

    /// <summary>curl의 평균 크기를 1로 맞추는 배율. flowSpeed가 평균 흐름 속도가 되도록 한다.</summary>
    static float ComputeCurlScale()
    {
        const int Samples = 32;
        float sum = 0f;
        for (int y = 0; y < Samples; y++)
            for (int x = 0; x < Samples; x++)
                sum += NoiseCurl(x * 0.37f, y * 0.37f).magnitude;
        return Samples * Samples / Mathf.Max(sum, 0.0001f);
    }

    /// <summary>격자에 입자 밀도(평균 = 1)를 쌓고, 칸마다 밀도가 낮은 쪽을 향하는 속도를 구한다.</summary>
    void BuildSpreadField(int count, float minX, float minY, float cellsPerX, float cellsPerY)
    {
        System.Array.Clear(density, 0, density.Length);
        float weight = density.Length / (float)Mathf.Max(count, 1);
        for (int i = 0; i < count; i++)
        {
            Vector3 p = buffer[i].position;
            GridCell((p.x - minX) * cellsPerX, (p.y - minY) * cellsPerY,
                out int i00, out int i10, out int i01, out int i11, out float fx, out float fy);
            density[i00] += (1f - fx) * (1f - fy) * weight;
            density[i10] += fx * (1f - fy) * weight;
            density[i01] += (1f - fx) * fy * weight;
            density[i11] += fx * fy * weight;
        }

        for (int y = 0; y < GridY; y++)
        {
            int up = (y + 1) % GridY * GridX, down = (y + GridY - 1) % GridY * GridX;
            for (int x = 0; x < GridX; x++)
            {
                int right = (x + 1) % GridX, left = (x + GridX - 1) % GridX;
                float gx = (density[y * GridX + right] - density[y * GridX + left]) * 0.5f * cellsPerX;
                float gy = (density[up + x] - density[down + x]) * 0.5f * cellsPerY;
                spreadField[y * GridX + x] =
                    Vector2.ClampMagnitude(new Vector2(-gx, -gy) * spreadStrength, spreadMaxSpeed);
            }
        }
    }

    Vector2 SampleSpread(float gx, float gy)
    {
        GridCell(gx, gy, out int i00, out int i10, out int i01, out int i11, out float fx, out float fy);
        return (spreadField[i00] * (1f - fx) + spreadField[i10] * fx) * (1f - fy)
             + (spreadField[i01] * (1f - fx) + spreadField[i11] * fx) * fy;
    }

    /// <summary>주변 네 칸의 번호와 보간 비율. 화면 wrap과 같이 양 끝이 이어진다.</summary>
    static void GridCell(float gx, float gy, out int i00, out int i10, out int i01, out int i11, out float fx, out float fy)
    {
        gx -= 0.5f; gy -= 0.5f; // 칸의 중심 기준
        int x0 = Mathf.FloorToInt(gx), y0 = Mathf.FloorToInt(gy);
        fx = gx - x0; fy = gy - y0;
        x0 = (x0 % GridX + GridX) % GridX;
        y0 = (y0 % GridY + GridY) % GridY;
        int x1 = (x0 + 1) % GridX, y1 = (y0 + 1) % GridY;
        i00 = y0 * GridX + x0; i10 = y0 * GridX + x1;
        i01 = y1 * GridX + x0; i11 = y1 * GridX + x1;
    }

    void SpawnWave(Vector2 center)
    {
        // 빈 슬롯, 없으면 가장 많이 퍼진(오래된) 파동을 교체
        int slot = 0;
        float largest = -1f;
        for (int w = 0; w < MaxWaves; w++)
        {
            if (!waves[w].active) { slot = w; break; }
            if (waves[w].radius > largest) { largest = waves[w].radius; slot = w; }
        }
        waves[slot] = new Wave { active = true, center = center, radius = 0f, prevRadius = 0f };
    }

    bool UpdateWaves(float dt)
    {
        bool any = false;
        for (int w = 0; w < MaxWaves; w++)
        {
            if (!waves[w].active) continue;
            if (waves[w].radius >= waveMaxRadius) { waves[w].active = false; continue; }
            waves[w].prevRadius = waves[w].radius;
            waves[w].radius += waveSpeed * dt;
            float fade = Mathf.Clamp01(1f - waves[w].radius / waveMaxRadius);
            waves[w].strength = waveImpulse * fade;
            any = true;
        }
        return any;
    }

    /// <summary>
    /// 입자 색은 1까지만 저장되므로, 렌더러에서 배율을 곱하고 입자 알파는 그만큼 나눈다.
    /// 평소 밝기는 그대로이고 발광할 때만 1보다 밝아질 수 있다.
    /// </summary>
    void ApplyBrightnessScale(float scale)
    {
        if (Mathf.Approximately(scale, brightnessScale)) return;
        brightnessScale = scale;
        Color c = psRenderer.sharedMaterial.GetColor(ColorId);
        psRenderer.GetPropertyBlock(mpb);
        mpb.SetColor(ColorId, new Color(c.r * scale, c.g * scale, c.b * scale, c.a));
        psRenderer.SetPropertyBlock(mpb);
    }

    /// <summary>확산 링을 진행시키고, 활성 파동과 확산 링을 발광 목록에 모은다.</summary>
    void CollectGlowFronts(float dt)
    {
        frontCount = 0;
        for (int w = 0; w < MaxWaves; w++)
        {
            if (!waves[w].active) continue;
            // 제곱근: 미는 힘보다 천천히 약해져 바깥쪽 입자도 눈에 띄게 빛난다
            float amount = Mathf.Sqrt(Mathf.Clamp01(1f - waves[w].radius / waveMaxRadius));
            fronts[frontCount++] = new GlowFront
            { center = waves[w].center, inner = waves[w].prevRadius, outer = waves[w].radius, amount = amount };
        }

        if (burstRingAge < 0f) return;
        burstRingAge += dt;
        float t = burstRingAge / burstRingDuration;
        if (t >= 1f) { burstRingAge = -1f; return; }

        float prev = burstRingRadius;
        float ease = 1f - (1f - t) * (1f - t) * (1f - t); // easeOutCubic: 처음 빠르게, 끝에서 느리게
        burstRingRadius = burstRadius * Mathf.Lerp(0.3f, burstRingScale, ease);
        fronts[frontCount++] = new GlowFront
        { center = burstCenter, inner = prev, outer = burstRingRadius, amount = burstGlowScale * BurstStrength * Mathf.Sqrt(1f - t) };
    }

    /// <summary>링이 이번 프레임에 지나간 입자는 amount, 바로 앞 입자는 거리에 따라 그보다 약하게, 나머지는 0.</summary>
    float FrontGlow(in GlowFront front, Vector2 pos)
    {
        float dSqr = (pos - front.center).sqrMagnitude;
        float reach = front.outer + waveGlowLead;
        if (dSqr > reach * reach || dSqr < front.inner * front.inner) return 0f;
        if (dSqr <= front.outer * front.outer) return front.amount;
        return front.amount * Smooth01((reach - Mathf.Sqrt(dSqr)) / waveGlowLead);
    }

    /// <summary>중심에서 바깥 방향 단위 벡터. 거의 중심에 있으면 입자별 고정 난수 방향.</summary>
    static Vector2 OutwardDir(Vector2 d, float dSqr, float rand01)
    {
        if (dSqr > 0.000001f) return d / Mathf.Sqrt(dSqr);
        float a = rand01 * 6.2832f;
        return new Vector2(Mathf.Cos(a), Mathf.Sin(a));
    }

    static float Smooth01(float x)
    {
        x = Mathf.Clamp01(x);
        return x * x * (3f - 2f * x);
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
