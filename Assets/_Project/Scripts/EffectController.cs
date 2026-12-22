using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 입력에 반응하는 시각 효과를 제어한다.
///  - 커서 궤적(Trail): 이동 속도에 따라 폭/길이/색 보간 (F02/F03)
///  - 파동 링: ParticleField의 파동 반경을 그대로 그린다 (F04)
///  - 응집/확산 빛: 홀드 중 Bloom이 서서히 강해지고, 해제 순간 확산 링 + 짧은 Bloom 강조 (F05/F06)
/// 링은 Awake에서 만든 LineRenderer 몇 개를 재사용한다 (입자마다 오브젝트를 만들지 않음).
/// </summary>
public class EffectController : MonoBehaviour
{
    static readonly int ColorId = Shader.PropertyToID("_Color");
    const int RingSegments = 72;

    [Header("References")]
    [SerializeField] InteractionInput input;
    [SerializeField] TrailRenderer trail;
    [SerializeField] ParticleField field;
    [SerializeField, Tooltip("비어 있으면 씬의 Volume을 찾는다")] Volume volume;
    [SerializeField, Tooltip("링 머티리얼. 비어 있으면 Trail 머티리얼을 사용")] Material ringMaterial;

    [Header("Trail (F02/F03)")]
    [SerializeField, Tooltip("느릴 때 궤적 폭")] float widthSlow = 0.07f;
    [SerializeField, Tooltip("빠를 때 궤적 폭")] float widthFast = 0.26f;
    [SerializeField, Tooltip("느릴 때 궤적 지속 시간(초)")] float timeSlow = 0.45f;
    [SerializeField, Tooltip("빠를 때 궤적 지속 시간(초)")] float timeFast = 0.9f;
    [SerializeField, ColorUsage(false, true), Tooltip("느릴 때 색 (HDR)")]
    Color colorSlow = new Color(0.35f, 0.85f, 1f) * 1.6f;
    [SerializeField, ColorUsage(false, true), Tooltip("빠를 때 색 (HDR, 흰색/금빛)")]
    Color colorFast = new Color(1f, 0.82f, 0.55f) * 3f;

    [Header("Wave Ring (F04)")]
    [SerializeField, ColorUsage(false, true)] Color waveRingColor = new Color(0.45f, 0.9f, 1f) * 1.8f;
    [SerializeField, Tooltip("파동 시작 시 링 두께")] float waveRingWidthStart = 0.16f;
    [SerializeField, Tooltip("파동 끝날 때 링 두께")] float waveRingWidthEnd = 0.45f;

    [Header("Burst Ring (F06)")]
    [SerializeField, ColorUsage(false, true)] Color burstRingColor = new Color(1f, 0.85f, 0.6f) * 2.2f;
    [SerializeField, Range(0.2f, 2f), Tooltip("확산 링 지속 시간(초)")] float burstRingDuration = 0.8f;
    [SerializeField, Tooltip("확산 범위 대비 링 최종 반경 배율")] float burstRingScale = 2f;
    [SerializeField] float burstRingWidth = 0.35f;

    [Header("Bloom (F05/F06)")]
    [SerializeField, Range(0f, 1f), Tooltip("응집 에너지 최대일 때 추가 Bloom")] float holdBloomBoost = 0.35f;
    [SerializeField, Range(0f, 2f), Tooltip("확산 순간 추가 Bloom (은은하게)")] float burstBloomBoost = 0.7f;
    [SerializeField, Range(0.5f, 10f), Tooltip("확산 Bloom이 사라지는 속도 (1/초)")] float burstBloomDecay = 3f;
    [SerializeField, Range(1f, 30f), Tooltip("Bloom 값 보간 속도 (1/초)")] float bloomSmoothing = 10f;

    MaterialPropertyBlock mpb;
    LineRenderer[] waveRings;
    LineRenderer burstRing;
    Vector3[] unitCircle;
    Vector3[] ringPoints;

    float burstAge = -1f;
    Vector2 burstCenter;
    float burstRadius, burstStrength;

    Bloom bloom;
    VolumeProfile runtimeProfile;
    float baseBloom, burstFlash, currentBloomBoost;

    void Awake()
    {
        mpb = new MaterialPropertyBlock();
        if (trail != null) SetupTrail();
        if (field == null) field = FindObjectOfType<ParticleField>();
        if (volume == null) volume = FindObjectOfType<Volume>();
        if (ringMaterial == null && trail != null) ringMaterial = trail.sharedMaterial;

        unitCircle = new Vector3[RingSegments];
        ringPoints = new Vector3[RingSegments];
        for (int i = 0; i < RingSegments; i++)
        {
            float a = i * Mathf.PI * 2f / RingSegments;
            unitCircle[i] = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
        }
        waveRings = new LineRenderer[ParticleField.MaxWaves];
        for (int i = 0; i < waveRings.Length; i++) waveRings[i] = CreateRing("WaveRing" + i);
        burstRing = CreateRing("BurstRing");

        // volume.profile은 공유 에셋의 런타임 복사본을 만든다 → 에셋 파일이 바뀌지 않음
        if (volume != null && volume.sharedProfile != null)
        {
            runtimeProfile = volume.profile;
            if (runtimeProfile.TryGet(out bloom)) baseBloom = bloom.intensity.value;
        }
    }

    void OnDestroy()
    {
        if (runtimeProfile != null) Destroy(runtimeProfile);
    }

    LineRenderer CreateRing(string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.sharedMaterial = ringMaterial;
        lr.useWorldSpace = true;
        lr.loop = true;
        lr.positionCount = RingSegments;
        lr.alignment = LineAlignment.View;
        lr.textureMode = LineTextureMode.Stretch;
        lr.shadowCastingMode = ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.enabled = false;
        return lr;
    }

    void SetupTrail()
    {
        trail.emitting = false;
        trail.minVertexDistance = 0.04f;
        trail.numCapVertices = 4;
        trail.alignment = LineAlignment.View;
        trail.widthCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0f));
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.6f, 0.4f), new GradientAlphaKey(0f, 1f) });
        trail.colorGradient = g;
    }

    void Update()
    {
        float dt = Time.deltaTime;
        UpdateTrail();
        UpdateWaveRings();
        UpdateBurstRing(dt);
        UpdateBloom(dt);
    }

    void UpdateTrail()
    {
        if (input == null || trail == null) return;

        if (!input.IsPointerActive)
        {
            // 화면 밖/포커스 상실: 새 궤적을 만들지 않고 남은 궤적은 자연 소멸
            trail.emitting = false;
            return;
        }

        if (input.PointerEnteredThisFrame)
        {
            // 화면 재진입 시 이전 위치에서 긴 선이 그어지지 않도록 초기화
            trail.transform.position = input.WorldPosition;
            trail.Clear();
        }
        trail.transform.position = input.WorldPosition;
        trail.emitting = true;

        float s = input.SpeedNormalized;
        trail.widthMultiplier = Mathf.Lerp(widthSlow, widthFast, s);
        trail.time = Mathf.Lerp(timeSlow, timeFast, s);

        trail.GetPropertyBlock(mpb);
        mpb.SetColor(ColorId, Color.Lerp(colorSlow, colorFast, s));
        trail.SetPropertyBlock(mpb);
    }

    void UpdateWaveRings()
    {
        if (field == null) return;
        for (int i = 0; i < waveRings.Length; i++)
        {
            LineRenderer lr = waveRings[i];
            if (!field.TryGetWave(i, out Vector2 center, out float radius, out float fade) || fade <= 0f)
            {
                lr.enabled = false;
                continue;
            }
            // 퍼질수록 두꺼워지고 옅어진다
            float alpha = fade * fade;
            DrawRing(lr, center, radius, Mathf.Lerp(waveRingWidthEnd, waveRingWidthStart, fade), waveRingColor, alpha);
        }
    }

    void UpdateBurstRing(float dt)
    {
        if (field != null && field.BurstThisFrame)
        {
            burstAge = 0f;
            burstCenter = field.BurstCenter;
            burstRadius = field.BurstRadius;
            burstStrength = field.BurstStrength;
            burstFlash = Mathf.Max(burstFlash, burstStrength);
        }

        if (burstAge < 0f) { burstRing.enabled = false; return; }

        burstAge += dt;
        float t = burstAge / burstRingDuration;
        if (t >= 1f) { burstAge = -1f; burstRing.enabled = false; return; }

        float ease = 1f - (1f - t) * (1f - t) * (1f - t); // easeOutCubic: 처음 빠르게, 끝에서 느리게
        float radius = burstRadius * Mathf.Lerp(0.3f, burstRingScale, ease);
        float alpha = (1f - t) * (1f - t) * burstStrength;
        DrawRing(burstRing, burstCenter, radius, burstRingWidth * (1f + t), burstRingColor, alpha);
    }

    void DrawRing(LineRenderer lr, Vector2 center, float radius, float width, Color hdrColor, float alpha)
    {
        Vector3 c = new Vector3(center.x, center.y, 0f);
        for (int i = 0; i < RingSegments; i++) ringPoints[i] = c + unitCircle[i] * radius;
        lr.SetPositions(ringPoints);
        lr.widthMultiplier = width;
        Color vertexColor = new Color(1f, 1f, 1f, alpha);
        lr.startColor = vertexColor;
        lr.endColor = vertexColor;
        lr.GetPropertyBlock(mpb);
        mpb.SetColor(ColorId, hdrColor);
        lr.SetPropertyBlock(mpb);
        lr.enabled = true;
    }

    void UpdateBloom(float dt)
    {
        if (bloom == null) return;
        burstFlash *= Mathf.Exp(-burstBloomDecay * dt);
        float charge = input != null ? input.HoldCharge : 0f;
        float target = holdBloomBoost * charge + burstBloomBoost * burstFlash;
        // 급격한 값 변화 방지: 목표값으로 지수 보간
        currentBloomBoost = Mathf.Lerp(currentBloomBoost, target, 1f - Mathf.Exp(-bloomSmoothing * dt));
        bloom.intensity.value = baseBloom + currentBloomBoost;
    }
}
