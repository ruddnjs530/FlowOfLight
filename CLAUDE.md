# CLAUDE.md — Flow of Light (인터랙티브 미디어아트)

기획서: `docs/MEDIA_ART_PLAN.md` (작업 전 반드시 참고). 마감 2026-12-26(토) 15:00, 총 작업 8~10시간.

## 프로젝트 환경
- Unity 2022.3.62f3 / C# / 입력: 기존 Input Manager(`UnityEngine.Input`) — 새 Input System 도입 금지
- 렌더링: URP 14.0.12 (Phase 1 시작 시 도입 예정, 승인 완료 후에만) / Linear 색 공간 / 1920×1080, 16:9
- 카메라: 고정 Orthographic, 입자 평면 z = 0

## 폴더 구조
```
Assets/_Project/
  Scenes/Main.unity
  Scripts/      InteractionInput.cs, ParticleField.cs, EffectController.cs
  Materials/    입자·궤적·링 머티리얼 (Additive 계열)
  Settings/     URP Asset, Renderer, Volume Profile
```
- 스크립트는 위 3개를 기본으로 한다. 매니저/인터페이스/이벤트 버스 등 추가 추상화 금지.
- 기존 `Assets/Scenes/SampleScene.unity`는 삭제하지 않는다.

## 구현 규칙
- 입자: 단일 `ParticleSystem` + `GetParticles/SetParticles`, 버퍼는 `Awake`에서 한 번만 할당. Update 내 `new`/LINQ/박싱 금지(GC 0 목표).
- 입자마다 Collider/Rigidbody/GameObject 생성 금지. VFX Graph, Compute Shader, 커스텀 렌더 패스 금지.
- 모든 힘은 거리 감쇠 + 최대 힘/최대 속도 제한. 화면 밖 입자는 반대편으로 wrap 하여 고갈 방지.
- 튜닝 값(반경, 힘, 감쇠, 색상, Trail 시간, 홀드 기준 0.3s 등)은 `[SerializeField]` + `[Header]`/`[Range]`로 Inspector 노출.
- 짧은 클릭(파동)과 홀드 해제(확산)는 상호 배타. 포커스 상실/화면 밖 이탈 시 홀드 상태 안전 해제.
- 시간 의존 값은 `Time.deltaTime` 사용, 급격한 값 변화는 `Mathf.Lerp`/`SmoothDamp`로 보간.
- Bloom은 은은하게(전체 백색화·강한 반복 섬광 금지). HUD/점수/메뉴 제작 금지.

## 작업 방식
- Phase 단위로 작게 변경하고, 각 Phase 완료 시 [구현 기능 / 변경 파일 / 검증 결과 / 다음 작업]을 보고한 후 사용자 승인을 받고 진행한다.
- 패키지 추가·프로젝트 설정 변경·에셋 삭제는 사전 설명 후 승인받는다. 외부/유료 에셋 사용 금지(필요 시 승인).
- 구현 후 컴파일 오류와 Console을 확인한다. 직접 확인하지 못한 동작(시각 결과, FPS 등)은 "미검증"으로 보고하고 성공으로 표현하지 않는다.
- 문제가 30분 이상 해결되지 않으면 원인·시도·대안을 정리해 범위를 조정한다. 무작정 재시도하지 않는다.
- 선택 기능(F07 소용돌이)은 F01~F06 완료 및 사용자 확인 후에만 착수.
- 제출 문서에 들어갈 수치·기능은 실제 검증된 것만 기록. AI 작성 부분과 사용자 직접 작업을 구분해 `docs/WORKLOG.md`에 간단히 남긴다.
- 문서·구조 설계보다 눈에 보이는 결과를 우선한다.
