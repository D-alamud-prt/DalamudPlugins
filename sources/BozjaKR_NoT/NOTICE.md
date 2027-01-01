# BozjaKR_NoT 수정 고지

이 플러그인은 [BozjaKR 0.6.2](https://github.com/Beneficial-Pea/DalamudPlugins/tree/98a61d3d0f98a1c1c9adf6b88a4c2b5397271d1f/plugins/BozjaKR)를 D-alamud-prt가 2026년 12월 30일에 수정한 버전입니다. 원본과 같은 [GNU AGPL 3.0](LICENSE)을 적용합니다.
전체 소스: https://github.com/D-alamud-prt/DalamudPlugins/tree/main/sources/BozjaKR_NoT

바꾼 내용

- '시크족과 재회하다' 참여 중 로스트 리플렉트 자동 사용과 재사용 시점 설정
- 리레이저 자동 사용
- 돌발로 이동할 때 우회 탐색이 5회 실패하면 우회 없이 이동 (0.6.4)
- 남부전선·자트노르 현재 날씨와 예보 표시 (0.6.5)
- 이름, 내부 이름, 창 제목 변경. 첫 실행 때 원본 설정을 복사

아래는 원본 고지입니다.

---

# BozjaKR 개발 참고 자료 및 라이선스

BozjaKR은 한국 서버의 보즈야 남부전선과 자트노르 고원용으로 2026년 12월 12일에 작성했습니다. [GNU AGPL 3.0](LICENSE)을 적용합니다.

- [BOCCHI 8ba4865](https://github.com/OhKannaDuh/BOCCHI/tree/8ba48655ebb7b3e6d37c401be5e60ca20569c981)에서 돌발 선별과 전투 모드 중복 전환 방지 방식을 참고했습니다.
- [Ocelot cd9742f](https://github.com/OhKannaDuh/Ocelot/tree/cd9742fc15a162fd9b9f5fc5579d0030c90ced4c)의 테마와 위젯을 수정해 사용했습니다. Copyright (c) 2025 Faye. [MIT 라이선스](Ocelot-LICENSE.txt)를 함께 배포합니다.

## 0.4.2 참고 자료

- [BozjaBuddy](https://github.com/kaleidocli/BozjaBuddy/tree/979dd4a5fac436e1045791b1d45d9518e9d1d6fc) · 선행 돌발과 후속 돌발 ID 관계를 확인했습니다.
- [cactbot Eureka](https://github.com/OverlayPlugin/cactbot/tree/36b206c78a6615bbedfaa9e0b74be24e0d2a9175/ui/eureka) · 돌발 등록 시점과 남부전선 및 자트노르의 연계 위치를 대조했습니다. BozjaKR은 Dalamud 돌발 목록을 사용합니다.

## 0.4.4 참고 자료

- [남부전선](https://ffxiv.consolegameswiki.com/wiki/The_Bozjan_Southern_Front)과 [자트노르](https://ffxiv.consolegameswiki.com/wiki/Zadnor)의 FFXIV Community Wiki 소환 조건 표와 [게임 데이터](https://github.com/xivapi/ffxiv-datamining/tree/master/csv/en)의 BNpcName, Fate, DynamicEvent 이름을 대조했습니다. 한국어 표기는 클라이언트에서 읽습니다.
- [BOCCHI](https://github.com/OhKannaDuh/BOCCHI/tree/8ba48655ebb7b3e6d37c401be5e60ca20569c981/BOCCHI.MobFarmer)의 대상 선택과 사냥 지점 설정을 참고했습니다.

## 0.4.6 참고 자료

- [Lifestream](https://github.com/NightmareXIV/Lifestream/tree/d4780877826ab1042f6a587f94236bbd523a7aa0/Lifestream)과 [Botja](https://github.com/solenmingco/Botja/blob/f25c55721ffd2225a2cfb0d2a547c833ed6a5a1a/Botja/Services/FateNavigationService.cs)의 거점 위치와 높이를 대조했습니다.

## 0.4.7 참고 자료

- [게임 데이터](https://github.com/xivapi/ffxiv-datamining/tree/master/csv/en)의 ENpcBase, Quest, CustomTalk 및 [의정관 대화](https://github.com/xivapi/ffxiv-datamining/blob/master/csv/en/custom/007/CtsMycMedal_00719.csv)를 확인했습니다.
- [ECommons](https://github.com/NightmareXIV/ECommons/tree/0c175f096d40f4bb339835185d4dff2988848dc3/ECommons/UIHelpers/AddonMasterImplementations)의 대화창 이벤트 처리를 참고했습니다. 아래는 해당 부분의 라이선스입니다.

MIT License

Copyright (c) 2023 NightmareXIV

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.