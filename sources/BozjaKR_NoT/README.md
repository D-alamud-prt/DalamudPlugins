# 보즈야 전선 도우미 KR_NoT

BozjaKR 0.6.2의 수정본입니다. 원본과 바꾼 내용은 [NOTICE.md](NOTICE.md)에 있습니다. 원본 BozjaKR과 명령어(`/bzkr`)가 같으니 둘 중 하나만 켜세요.

## 0.6.3.0

- 일반 돌발 → 시크족과 재회하다 하위에 **참여 중 로스트 리플렉트 자동 사용** 추가. 재사용 시점은 0~10초
- 전투 → **리레이저 자동 사용** 추가. 리레이즈 효과가 없으면 로스트 보관함에서 사용
- 첫 실행 때 원본 BozjaKR 설정을 복사

## 빌드

```
dotnet build src/BozjaKR/BozjaKR_NoT.csproj -c Release -p:DalamudLibPath=<Dalamud DLL 폴더>
dotnet run --project src/Tests
```
