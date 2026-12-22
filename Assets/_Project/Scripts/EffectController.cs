using UnityEngine;

/// <summary>
/// 커서 궤적(Trail) 등 입력에 반응하는 시각 효과를 제어한다.
/// Phase 1: 이동 속도에 따라 궤적의 폭/길이/색/밝기가 보간되어 변한다.
/// </summary>
public class EffectController : MonoBehaviour
{
    static readonly int ColorId = Shader.PropertyToID("_Color");

    [Header("References")]
    [SerializeField] InteractionInput input;
    [SerializeField] TrailRenderer trail;

    [Header("Trail (F02/F03)")]
    [SerializeField, Tooltip("느릴 때 궤적 폭")] float widthSlow = 0.07f;
    [SerializeField, Tooltip("빠를 때 궤적 폭")] float widthFast = 0.26f;
    [SerializeField, Tooltip("느릴 때 궤적 지속 시간(초)")] float timeSlow = 0.45f;
    [SerializeField, Tooltip("빠를 때 궤적 지속 시간(초)")] float timeFast = 0.9f;
    [SerializeField, ColorUsage(false, true), Tooltip("느릴 때 색 (HDR)")]
    Color colorSlow = new Color(0.35f, 0.85f, 1f) * 1.6f;
    [SerializeField, ColorUsage(false, true), Tooltip("빠를 때 색 (HDR, 흰색/금빛)")]
    Color colorFast = new Color(1f, 0.82f, 0.55f) * 3f;

    MaterialPropertyBlock mpb;

    void Awake()
    {
        mpb = new MaterialPropertyBlock();
        if (trail != null) SetupTrail();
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
}
