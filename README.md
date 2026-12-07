# Making Of Winter

스키장을 배경으로 한 Unity 애니메이션 프로젝트입니다. 최종 씬에는 캐릭터 동작, 카메라 편집, 눈 효과, 스키 리프트, 효과음이 포함되어 있습니다.

## 프로젝트 다운로드

모델과 애니메이션 캐시까지 받으려면 Git LFS를 지원하는 방식으로 저장소를 클론합니다.

### GitHub Desktop

1. GitHub 저장소에서 **Code → Open with GitHub Desktop**을 선택합니다.
2. 저장할 위치를 선택하고 **Clone**을 누릅니다.
3. Git LFS 초기화 안내가 나오면 진행하고 다운로드가 완료될 때까지 기다립니다.

### PowerShell

Git과 Git LFS가 설치된 상태에서, 프로젝트를 저장할 상위 폴더를 PowerShell로 열고 실행합니다.

```powershell
git lfs install
git clone https://github.com/SeungJun221/Making_Of_Winter.git
cd Making_Of_Winter
git lfs pull
```

## Unity에서 열기

1. Unity Hub에서 **Projects → Add → Add project from disk**를 선택합니다.
2. `Assets`, `Packages`, `ProjectSettings`가 들어 있는 `Making_Of_Winter` 폴더를 선택합니다.
3. **Unity 6000.6.0f1**로 프로젝트를 열고 에셋 가져오기가 끝날 때까지 기다립니다.
4. Project 창에서 `Assets/Making Of Winter/Work/Making Of Winter.unity` 씬을 엽니다.
5. **Play**를 누르면 **Game** 탭에서 완성된 시퀀스를 볼 수 있습니다. 컷을 살펴보려면 Hierarchy에서 `Shot Timeline`을 선택하고 **Window → Sequencing → Timeline**을 엽니다.
