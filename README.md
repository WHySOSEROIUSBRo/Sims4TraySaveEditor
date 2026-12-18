# 심즈 4 Tray 세이브 편집기

[English README](README.en.md) · [베타 0.92 다운로드](https://github.com/WHySOSEROIUSBRo/Sims4TraySaveEditor/raw/refs/heads/main/release/Sims4TraySaveEditor-Beta-0.92.zip) · [스타팅 세이브](starting-save/Slot_0000002b.save?raw=true)

**버전** 베타 0.92 · **제작자** 당근빠따랄 · **작성일** 2026-12-17 · **업데이트** 2026-12-19

> 니들 스타팅 맵 만들기 편하게 해주려고. AI로 만듬. 토큰 남으면 버전 업데이트함.
>
> 포크든 개조든 공유든 니들 멋대로 해도 신경 안 씀. 오히려 좋아.

심즈 4를 켜지 않고, 기존 세이브의 월드에 Tray 가족을 배치해 새 스타팅 세이브를 만드는 Windows 편집기입니다. 어느 집에 누가 살지 정하고, 심과 가족의 설정을 바꾼 다음 게임에서 열 수 있는 별도 슬롯으로 저장합니다.

![월드 지도와 지도 도구 모음](screenshots/01-world-map.png)

## 시작하기

1. [베타 0.92 ZIP](https://github.com/WHySOSEROIUSBRo/Sims4TraySaveEditor/raw/refs/heads/main/release/Sims4TraySaveEditor-Beta-0.92.zip)을 풀고 `exe/Sims4TraySaveEditor-Beta-0.92.exe`를 엽니다.
2. 기준 세이브를 엽니다. 프로그램은 Windows 문서 폴더의 `Electronic Arts/The Sims 4` 아래에서 `saves`와 `Tray`를 읽습니다. 아래에 포함된 스타팅 세이브도 기준으로 사용할 수 있습니다.
3. 지도에서 부지와 가구를 선택하고 입주와 편집을 적용합니다. 배치표에서 저장할 작업을 확인할 수 있습니다.
4. 세이브를 저장합니다. 편집기는 비어 있는 슬롯 번호에 `Slot_XXXXXXXX.save`를 만들고, 게임의 **게임 불러오기** 메뉴에서 해당 슬롯을 열 수 있습니다.

## 스타팅 세이브

**파일명** [`Slot_0000002b.save`](starting-save/Slot_0000002b.save?raw=true)

ZIP의 `starting-save/` 폴더에 포함된 스타팅 세이브입니다. 공개 배포용 복사본의 EA 계정 메타데이터는 익명화했습니다. 게임을 종료한 상태에서 원래 파일명 그대로 `문서/Electronic Arts/The Sims 4/saves` 폴더에 복사하고 심즈 4의 **게임 불러오기**에서 해당 슬롯을 엽니다. 같은 이름의 파일이 있다면 기존 슬롯을 먼저 백업해 주세요. 편집기에서도 이 슬롯을 기준 세이브로 선택할 수 있습니다. 사용된 DLC와 CC에 따라 다른 PC에서 가구, 심의 외형 및 부지 상태가 달라질 수 있습니다. 공개용 복사본의 실제 인게임 로딩 테스트는 아직 진행 전입니다.

## 베타 0.92 변경 사항

- **Tray 입주 오류**를 수정했습니다. 참 가문처럼 Tray에 약혼·연인 관계가 포함된 가구도 확인된 관계를 등록할 수 있습니다. Tray에서 관계 점수를 알 수 없을 때는 게임의 일반적인 수치를 사용해 초기화합니다.
- **주거 부지 판별**을 개선했습니다. 샌미슈노 등의 지원 아파트 세대와 펜트하우스, 브라이트체스터 등의 일반 주거 부지를 대상으로 부지와 소유권을 확인한 뒤 입주시킵니다.
- **특성 추가** 목록을 확대했습니다. 설치된 콘텐츠에서 검증된 특성을 추가하거나 제거할 수 있습니다. 기존 모드 특성은 편집 범위 밖의 데이터로 보존합니다.
- **직업 편집**을 별도 지도 버튼과 패널에 추가했습니다. 지원하는 직업, 진로와 직급을 선택하고 변경하거나 제거할 수 있습니다. 기술을 추가해도 심·기술 화면을 계속 사용할 수 있습니다.
- **학교 설정**에서 초등학생과 고등학생 성적 F·D·C·B·A를 설정합니다. 지원되는 청소년은 자퇴와 재입학을 설정할 수 있으며 자퇴 특성과 학교 등록 상태가 함께 갱신됩니다.
- **오컬트 설정**에서 청소년 이상의 일반 심을 외계인, 뱀파이어, 인어, 마법사, 늑대인간, 요정 또는 유령으로 전환할 수 있습니다. 요정 등 필요한 DLC가 없거나 나이·외형·상태가 맞지 않으면 선택 사유를 보여줍니다. 유령은 화재, 굶주림, 익사, 노령 사망 중 확인된 사인을 고릅니다. 기존 종족의 저장된 외형은 보존하며, 새 변신 외형은 게임의 로딩 과정에서 생성합니다.

### 베타 0.91 변경 사항

- **Tray 입주**에서 베일리-문의 게임 현지화 이름을 처리합니다. 검증된 개와 고양이도 가족과 함께 가져올 수 있습니다.
- **청소년으로 변경**하면 생애 단계와 경과 일수를 맞추고, 학교 등록 대상이면 등록 처리도 합니다. 호환되는 직업은 유지하고, 지원하는 성인 직업은 이력을 보존한 채 정리합니다. 임신 중이거나 진행 중인 직업 등 안전하게 전환할 수 없는 상태에서는 이유를 표시합니다.
- **DNA 족보**에서 중심 심 좌우의 `＋`로 형제자매를 추가합니다. 부모가 아직 없는 경우와 부모 한 명 또는 두 명을 공유하는 경우를 고를 수 있고, 의붓 형제자매와 입양 자녀·형제자매도 설정할 수 있습니다.
- **가족 사진**은 Tray 가구나 심을 배치한 뒤 새 슬롯을 다시 열어도 표시됩니다. 편집기는 확인한 초상과 Tray 연결 정보를 이 PC의 편집기 데이터 폴더에 기록합니다. 복사된 초상은 원본 Tray 파일을 옮겨도 이 PC에서 볼 수 있습니다. 이전 버전에서 만든 슬롯은 현재의 Tray와 일치가 확인된 사진을 표시합니다.

## 기능

| 화면 | 할 수 있는 일 |
| --- | --- |
| 월드 지도 | 월드를 넘기고 부지에 마우스를 올려 윤곽을 확인합니다. 말풍선에서 부지 이름, 유형, 크기, 기본 토지가와 거주 가구를 봅니다. 확인된 가족 사진이 있으면 함께 표시합니다. |
| 입주와 퇴거 | 빈 주거 부지나 퇴거를 예약한 주거 부지에 Tray·내 라이브러리·세이브의 미입주 가구를 배치합니다. 빠른 마을 편집은 내 라이브러리의 배치 가능한 가족을 사용합니다. |
| 라이브러리와 가구 | `Tray`에는 아직 라이브러리에 넣지 않은 가구가, `내 라이브러리`에는 추가한 가구가, `ALL`에는 둘 다 표시됩니다. 초상을 보며 고르고, 가구원 한 명을 다른 Tray 가구에서 복사해 추가하거나 대상 가구 명단에서 빼고, 자금을 편집할 수 있습니다. |
| 심·기술 | 심 이름과 성, 가구원 성 일괄 변경, 지원 기술의 레벨·추가·삭제, 지원 특성, 생애 단계와 경과 일수, 지원 오컬트 형태, 욕구와 임시 감정을 편집합니다. |
| 직업과 학교 | 지원 직업의 진로·직급을 설정하거나 제거합니다. 학교 성적 F부터 A까지 설정하고, 지원되는 고등학교 자퇴·재입학 상태와 관련 특성을 함께 갱신합니다. |
| 관계와 혈연 | 다른 부지와 월드의 가구원까지 골라 우정·로맨스와 지원하는 방향성 감정을 설정합니다. DNA 족보에서 중심 심을 바꾸고 `＋` 위치로 연결하며, 일부 특수 관계를 지정할 수 있습니다. |
| 시작 가구 | 부지 말풍선의 다이아몬드로 새 슬롯을 불러올 때 시작할 가구를 하나 고릅니다. 다른 가구를 고르면 이전 선택이 꺼지고, 선택한 다이아몬드를 다시 누르면 시작 가구를 해제합니다. |
| 검토와 복구 | 배치표를 CSV로 내보내고, 지원하는 편집을 되돌리거나 다시 적용합니다. 변경 초안을 30초 간격으로 복구용으로 기록하며, CC·DLC 점검 결과는 TXT로 저장할 수 있습니다. 한국어와 영어 UI를 지원합니다. |

## 실제 화면

| 빈 부지에서 입주 시작 | DNA 족보 | 심·기술 편집 |
| --- | --- | --- |
| ![빈 주거 부지와 입주 메뉴](screenshots/02-vacant-lot.png) | ![초상과 연결선이 있는 혈연 족보](screenshots/03-family-tree.png) | ![기술 레벨, 특성, 상태를 설정하는 패널](screenshots/04-sim-editor.png) |

## 지원 범위

- 저장 쓰기는 **심즈 4 세이브 빌드 `1.129.39.1030`**을 지원합니다. 기존 세이브를 열어 작업하면 편집 결과가 별도 슬롯에 저장됩니다.
- **새로운 세이브 생성**으로 기본 NPC 마을을 시작하려면 호환되는 기본 마을 파일이 필요합니다. 해당 기본 마을 파일은 별도 준비가 필요합니다. 공개 ZIP은 스타팅 세이브 `Slot_0000002b.save`를 함께 제공합니다. 이 파일이나 본인의 기존 세이브를 열어 작업할 수 있습니다.
- 변경 사항은 복사본에 저장하고 다시 읽어 확인했습니다. 심즈 4 클라이언트에서 새 기능을 직접 플레이하는 테스트는 아직 진행 전입니다.
- 입주는 검증된 일반 주거 부지와 확인 가능한 아파트 세대를 대상으로 합니다. Tray 파일은 가구 구성과 외형 데이터를 확인한 뒤 가져옵니다. 일부 특수 상태·종족·오컬트 외형이나 참조는 검증을 통과해야 합니다. 신규 오컬트 전환은 청소년 이상 일반 심을 대상으로 하며, 기존 오컬트 간 강제 교체와 유령 부활은 아직 지원하지 않습니다. 오컬트와 모드 특성은 지원되는 범위에서 편집하며, 편집 대상 밖의 원본 필드는 보존합니다.
- CC·DLC 점검은 설치 파일과 참조를 대조합니다. 게임에서 CC를 보려면 해당 파일이 설치되어 있어야 합니다. 건축물이나 부지 자체를 편집하는 버튼은 구현 중입니다.

## 소스와 데이터 흐름

`source/`는 C# WinForms 코드와 빌드에 쓰는 지도·아이콘·폰트 리소스를 담고 있습니다.

```mermaid
flowchart TD
    Save["기준 Slot_XXXXXXXX.save"] --> Catalog["SaveCatalog → SaveSnapshot"]
    Tray["Tray 가구 파일과 초상"] --> Library["TrayLibrary / TrayImport → TrayFamily"]
    Map["지도 매핑·DLC·설치 CC 참조"] --> UI["PlannerForm과 편집 패널"]
    Catalog --> UI
    Library --> UI
    UI --> Draft["Placement / EditorSaveChange"]
    Draft --> Preview["지도 미리보기·배치표·복구 초안"]
    Save --> Write["EditorSaveWriter / SlotCopy"]
    Draft --> Write
    Write --> NewSave["검증된 새 Slot_XXXXXXXX.save"]
    Write --> Portraits["저장된 가구·심 ID와 Tray 초상 연결"]
    Portraits --> UI
```

| 코드 | 입력과 출력 |
| --- | --- |
| [Program.cs](source/Program.cs), [SaveCatalog.cs](source/SaveCatalog.cs) | `Program`이 문서 폴더를 찾고 편집기를 시작합니다. `SaveCatalog.Load`는 DBPF 세이브를 읽어 월드·부지·가구·심과 기준 파일의 지문이 담긴 `SaveSnapshot`을 만듭니다. |
| [TrayLibrary.cs](source/TrayLibrary.cs), [TrayImport.cs](source/TrayImport.cs) | `.householdbinary`와 연결된 자료에서 `TrayFamily`와 초상 경로를 읽고, 입주·멤버 복사 전에 가구원과 외형 참조를 검사합니다. |
| [PhotoCatalog.cs](source/PhotoCatalog.cs), [MapCanvas.cs](source/MapCanvas.cs), [FamilyDependencyAudit.cs](source/FamilyDependencyAudit.cs) | 지도 좌표와 세이브 부지 ID를 매핑해 클릭 영역을 표시하고, 설치 파일을 읽어 CC·DLC 참조의 점검 결과를 만듭니다. |
| [PlannerForm.cs](source/PlannerForm.cs), [PlannerTrayMemberWorkspace.cs](source/PlannerTrayMemberWorkspace.cs), [RelationshipWorkspace.cs](source/RelationshipWorkspace.cs), [GenealogyWorkspace.cs](source/GenealogyWorkspace.cs), [SimSkillsWorkspace.cs](source/SimSkillsWorkspace.cs) | 선택한 부지와 심, 입력한 값을 `Placement`와 `EditorSaveChange`로 기록합니다. 저장된 심은 세이브 ID로, 아직 가져오지 않은 심은 Tray 파일과 그 안의 심 ID로 구분합니다. |
| [EditorSaveWriter.cs](source/EditorSaveWriter.cs), [EditorSaveWriterWire.cs](source/EditorSaveWriterWire.cs), [SlotCopy.cs](source/SlotCopy.cs) | 기준 지문과 작업을 검증하고, 필요한 경우 새 심·가구 ID를 배정해 서로의 참조를 연결합니다. 수정 대상 밖의 protobuf 필드를 보존하고, 임시로 쓴 결과를 확인한 뒤 새 슬롯으로 옮깁니다. |
| [CareerCatalog.cs](source/CareerCatalog.cs), [EditorSaveWriterCareers.cs](source/EditorSaveWriterCareers.cs), [EditorSaveWriterSchoolGrade.cs](source/EditorSaveWriterSchoolGrade.cs), [EditorSaveWriterOccult.cs](source/EditorSaveWriterOccult.cs) | 설치된 게임의 직업·직급·학년·오컬트 정보를 선택지와 연결합니다. 직업·학업 상태 또는 오컬트 전환을 세이브에 기록하고 다시 읽어 검증합니다. |
| [PlannerPortraits.cs](source/PlannerPortraits.cs), [SavedTrayLinks.cs](source/SavedTrayLinks.cs), [ResidentPortraitStore.cs](source/ResidentPortraitStore.cs) | 저장하면서 확정한 가구·심 ID를 사용해 Tray 출처와 초상을 편집기 데이터 폴더에 기록합니다. 다음에 슬롯을 열면 이 연결을 사용합니다. |
| [PlannerDraftHistory.cs](source/PlannerDraftHistory.cs), [DraftRecoveryStore.cs](source/DraftRecoveryStore.cs) | 작업 이력과 복구 체크포인트를 관리합니다. 복구할 때 기준 세이브가 초안에 기록된 파일과 일치하는지 확인합니다. |

### 재빌드

64비트 Windows, .NET Framework 컴파일러, Node.js가 필요합니다. 저장소 루트에서 PowerShell로 실행합니다.

```powershell
& .\source\Build-Editor.ps1 -OutputPath .\Sims4TraySaveEditor-Beta-0.92.exe
```

지도 출처는 [지도 데이터](source/MapPhotoMapping.json), 글꼴 조건은 [LINE Seed KR 라이선스](source/fonts/LINESeedKR-OFL.txt)를 참고하세요. 제작자의 포크·개조·공유 허용은 이 프로젝트의 코드에 대한 안내입니다.
