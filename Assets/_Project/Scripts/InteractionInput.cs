using UnityEngine;

/// <summary>
/// 마우스 입력을 입자 평면(z=0)의 월드 좌표/속도/버튼 상태로 변환한다.
/// 다른 컴포넌트보다 먼저 실행되어 같은 프레임의 값을 제공한다.
/// </summary>
[DefaultExecutionOrder(-100)]
public class InteractionInput : MonoBehaviour
{
    public enum PressState { None, Pressing, Holding }

    [Header("References")]
    [SerializeField] Camera cam;

    [Header("Speed")]
    [SerializeField, Tooltip("이 속도(월드 단위/초) 이상이면 '빠른 이동' 강도 1")]
    float fastSpeed = 22f;
    [SerializeField, Range(0.01f, 0.5f), Tooltip("속도 강도 보간 시간 (클수록 부드럽게 변화)")]
    float speedSmoothTime = 0.12f;
    [SerializeField, Range(0.01f, 0.3f), Tooltip("이동 방향/속도 벡터 보간 시간")]
    float velocitySmoothTime = 0.05f;

    [Header("Click / Hold")]
    [SerializeField, Range(0.1f, 1f), Tooltip("이 시간 이상 누르면 홀드(응집) 상태")]
    float holdThreshold = 0.3f;
    [SerializeField, Range(0.2f, 5f), Tooltip("홀드 시작 후 응집 에너지가 최대(1)까지 차는 시간(초)")]
    float chargeTime = 1.5f;

    /// <summary>커서의 월드 좌표 (z=0 평면).</summary>
    public Vector2 WorldPosition { get; private set; }
    /// <summary>보간된 커서 속도 (월드 단위/초).</summary>
    public Vector2 Velocity { get; private set; }
    /// <summary>보간된 속도 강도 0(정지)~1(빠름).</summary>
    public float SpeedNormalized { get; private set; }
    /// <summary>커서가 화면 안에 있고 창이 포커스 상태인지.</summary>
    public bool IsPointerActive { get; private set; }
    /// <summary>이번 프레임에 포인터가 다시 활성화되었는지 (궤적 초기화용).</summary>
    public bool PointerEnteredThisFrame { get; private set; }

    public PressState State { get; private set; }
    public float HoldTime { get; private set; }
    /// <summary>이번 프레임에 짧은 클릭이 해제됨 → 파동(F04).</summary>
    public bool ShortClickThisFrame { get; private set; }
    /// <summary>이번 프레임에 홀드가 해제됨 → 확산(F06).</summary>
    public bool HoldReleasedThisFrame { get; private set; }
    /// <summary>홀드 해제 순간의 응집 에너지 0~1 (확산 세기).</summary>
    public float ReleaseCharge { get; private set; }
    public float HoldThreshold => holdThreshold;

    /// <summary>응집 에너지 0~1. 홀드 상태에서 chargeTime 동안 선형으로 증가, 그 외에는 0.</summary>
    public float HoldCharge => State == PressState.Holding
        ? Mathf.Clamp01((HoldTime - holdThreshold) / chargeTime)
        : 0f;

    Vector2 prevWorldPos;
    Vector2 velocitySmoothRef;
    float speedSmoothRef;
    bool hasFocus = true;

    void Awake()
    {
        if (cam == null) cam = Camera.main;
    }

    void OnApplicationFocus(bool focus)
    {
        hasFocus = focus;
        if (!focus) ResetPress();
    }

    void OnDisable()
    {
        ResetPress();
        IsPointerActive = false;
    }

    void Update()
    {
        ShortClickThisFrame = false;
        HoldReleasedThisFrame = false;
        PointerEnteredThisFrame = false;

        float dt = Time.deltaTime;
        Vector3 mouse = Input.mousePosition;
        bool inScreen = mouse.x >= 0f && mouse.y >= 0f && mouse.x <= Screen.width && mouse.y <= Screen.height;
        bool active = hasFocus && inScreen && cam != null;

        if (!active)
        {
            if (IsPointerActive) ResetPress();
            IsPointerActive = false;
            // 입력이 없으면 속도를 부드럽게 0으로 되돌린다.
            Velocity = Vector2.SmoothDamp(Velocity, Vector2.zero, ref velocitySmoothRef, velocitySmoothTime, Mathf.Infinity, dt);
            SpeedNormalized = Mathf.SmoothDamp(SpeedNormalized, 0f, ref speedSmoothRef, speedSmoothTime, Mathf.Infinity, dt);
            return;
        }

        Vector2 world = cam.ScreenToWorldPoint(new Vector3(mouse.x, mouse.y, -cam.transform.position.z));

        if (!IsPointerActive)
        {
            // 재진입 시 이전 위치와의 차이로 속도가 튀지 않도록 기준점을 리셋한다.
            prevWorldPos = world;
            PointerEnteredThisFrame = true;
        }
        IsPointerActive = true;
        WorldPosition = world;

        if (dt > 0f)
        {
            Vector2 rawVelocity = (world - prevWorldPos) / dt;
            Velocity = Vector2.SmoothDamp(Velocity, rawVelocity, ref velocitySmoothRef, velocitySmoothTime, Mathf.Infinity, dt);
            float targetSpeed = Mathf.Clamp01(rawVelocity.magnitude / fastSpeed);
            SpeedNormalized = Mathf.SmoothDamp(SpeedNormalized, targetSpeed, ref speedSmoothRef, speedSmoothTime, Mathf.Infinity, dt);
        }
        prevWorldPos = world;

        UpdatePress(dt);
    }

    void UpdatePress(float dt)
    {
        bool down = Input.GetMouseButtonDown(0);
        bool held = Input.GetMouseButton(0);

        if (State == PressState.None)
        {
            if (down)
            {
                State = PressState.Pressing;
                HoldTime = 0f;
            }
            return;
        }

        if (held)
        {
            HoldTime += dt;
            if (State == PressState.Pressing && HoldTime >= holdThreshold)
                State = PressState.Holding;
            return;
        }

        // 버튼 해제: 짧은 클릭과 홀드 해제는 상호 배타적으로 하나만 발생한다.
        if (State == PressState.Pressing) ShortClickThisFrame = true;
        else
        {
            ReleaseCharge = HoldCharge; // State를 None으로 바꾸기 전에 읽어야 한다
            HoldReleasedThisFrame = true;
        }
        State = PressState.None;
        HoldTime = 0f;
    }

    /// <summary>포커스 상실/화면 이탈 시: 이벤트 없이 안전하게 기본 상태로 복귀.</summary>
    void ResetPress()
    {
        State = PressState.None;
        HoldTime = 0f;
    }
}
