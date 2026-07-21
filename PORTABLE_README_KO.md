# YouTube Music Floating Player Portable 사용법

## 다른 PC에 설치하기

1. 이 패키지를 원하는 위치에 압축 해제합니다.

   예:

   ```text
   C:\Tools\ytmusic-floating-player
   ```

2. 플로팅 앱을 실행합니다.

   ```text
   app\YtmFloatingPlayer.exe
   ```

   또는:

   ```text
   app\start.bat
   ```

3. Chrome 확장을 로드합니다.

   - Chrome에서 `chrome://extensions` 열기
   - 우측 상단 `개발자 모드` 켜기
   - `압축해제된 확장 프로그램을 로드합니다` 클릭
   - 이 폴더 선택:

     ```text
     extension
     ```

4. Chrome 또는 YouTube Music PWA에서 엽니다.

   ```text
   https://music.youtube.com
   ```

5. 곡을 재생하면 플로팅 앱에 현재 곡과 다음 곡이 표시됩니다.
   `Vol` 슬라이더를 드래그하거나 슬라이더 위에서 마우스 휠을 돌리면
   YouTube Music 음량을 조절할 수 있습니다.

## 주의사항

- 플로팅 앱이 먼저 실행되어 있어야 Chrome 확장이 연결됩니다.
- 음량 슬라이더가 반응하지 않으면 `chrome://extensions`에서 이 확장을
  새로고침한 뒤 YouTube Music 탭도 새로고침하세요.
- Windows SmartScreen 경고가 뜰 수 있습니다. 직접 만든 unsigned 실행 파일이라서 그렇습니다.
- Windows 10/11이면 보통 바로 실행됩니다. 실행이 안 되면 .NET Framework 4.8이 필요할 수 있습니다.
- 삭제하려면 앱을 종료하고, Chrome 확장 관리 화면에서 확장을 제거한 뒤 폴더를 지우면 됩니다.
