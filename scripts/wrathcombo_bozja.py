#!/usr/bin/env python3
"""Wrath Combo(puni.sh)의 새 버전이 나오면, 같은 버전 소스에 보즈야 패치를 적용해 빌드한 사본을 이 저장소에 올린다.

패치 내용 (patches/wrathcombo/apply.py):
  - 보즈야 옵션을 탱커 / 힐러 / 딜러 구간으로 나누고, 로스트 액션 전부를 옵션으로 넣는다.
  - 델루브룸 레기나이(지역 용도가 대규모 레이드)에서도 보즈야로 인식하게 고친다.

방법: PunishXIV/WrathCombo 의 버전 태그(예: 1.0.4.28)를 받아 apply.py 로 소스를 고치고 dotnet 으로 빌드한 뒤,
      puni.sh 원본 zip 에서 빌드 결과와 이름이 같은 파일(WrathCombo.dll, 리소스 dll 등)만 바꿔 끼운다.
      원본과 내부 이름이 같으므로(설정 그대로 유지) 버전 앞자리에 100을 더하고 끝자리에 패치 번호를 붙인다.
      (1.0.4.28 → 101.0.4.28xx, xx = PATCH_REV)

GitHub Actions(.github/workflows/wrathcombo-bozja.yml)가 3시간마다 실행한다. .NET 10 SDK, git 이 필요하다.
직접 실행: DALAMUD_DIR=<Dalamud 배포본 폴더> python3 scripts/wrathcombo_bozja.py
"""
import io
import json
import os
import subprocess
import sys
import tempfile
import time
import urllib.request
import zipfile

# puni.sh zip 에는 CRC 값이 틀리게 적힌 항목이 있을 수 있다 (questionable_cn.py 참고).
zipfile.ZipExtFile._update_crc = lambda self, newdata: None  # type: ignore[assignment]

UPSTREAM = "https://love.puni.sh/ment.json"
OWNER = "D-alamud-prt"
PUBLIC_REPO = "DalamudPlugins"
RAW = f"https://raw.githubusercontent.com/{OWNER}/{PUBLIC_REPO}/main"
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
INTERNAL = "WrathCombo"
SOURCE = "https://github.com/PunishXIV/WrathCombo"
DLL = "WrathCombo.dll"
BUMP = 100
# 패치 내용을 바꾸면 이 숫자를 올린다 → 같은 원본 버전이라도 다시 만들고, 버전 끝자리에 반영돼 인게임 업데이트가 뜬다
PATCH_REV = 10


def fetch(url: str) -> bytes:
    req = urllib.request.Request(url, headers={"User-Agent": "D-alamud-prt-DalamudPlugins"})
    with urllib.request.urlopen(req, timeout=120) as r:
        return r.read()


def bump(version: str) -> str:
    parts = [int(p) for p in version.split(".")]
    while len(parts) < 4:
        parts.append(0)
    parts[0] += BUMP
    # 끝자리 = 원본 끝자리 × 100 + PATCH_REV (1.0.4.28 → 101.0.4.2803). 패치만 고쳐도 버전이 올라가 업데이트가 뜬다.
    parts[3] = parts[3] * 100 + PATCH_REV
    return ".".join(str(p) for p in parts[:4])


def read_entry(z: zipfile.ZipFile, info: zipfile.ZipInfo) -> bytes:
    data = z.read(info)
    if len(data) != info.file_size:
        raise RuntimeError(f"zip 항목 크기가 다름: {info.filename} ({len(data)} != {info.file_size})")
    return data


def build(version: str, tmp: str) -> str:
    """원본 버전 태그 소스를 받아 패치하고 빌드한다. 빌드 결과 폴더를 돌려준다."""
    src = os.path.join(tmp, "src")
    subprocess.run(["git", "clone", "-q", "--depth", "1", "--branch", version, "--recurse-submodules",
                    "--shallow-submodules", SOURCE, src], check=True)
    subprocess.run([sys.executable, os.path.join(ROOT, "patches", "wrathcombo", "apply.py"), src], check=True)
    dalamud = os.environ.get("DALAMUD_DIR", "")
    if not dalamud:
        raise RuntimeError("DALAMUD_DIR(Dalamud 배포본 폴더)가 필요함")
    out = os.path.join(tmp, "out")
    subprocess.run(["dotnet", "build", os.path.join(src, "WrathCombo", "WrathCombo.csproj"), "-c", "Release",
                    f"-p:DalamudLibPath={dalamud.rstrip('/')}/", f"-p:OutputPath={out}/", "-nologo", "-v:minimal"],
                   check=True)
    return out


def main() -> int:
    upstream = json.loads(fetch(UPSTREAM).decode("utf-8-sig"))
    src = next((e for e in upstream if e.get("InternalName") == INTERNAL), None)
    if src is None:
        print("!! puni.sh 저장소에 WrathCombo 항목이 없음", file=sys.stderr)
        return 1

    up_version = src["AssemblyVersion"]
    version = bump(up_version)

    repo_path = os.path.join(ROOT, "repo.json")
    with open(repo_path, encoding="utf-8-sig") as f:
        entries = json.load(f)

    current = next((e for e in entries if e.get("InternalName") == INTERNAL), None)
    zip_path = os.path.join(ROOT, "plugins", INTERNAL, "latest.zip")
    if (current and current.get("UpstreamVersion") == up_version
            and current.get("PatchRev") == PATCH_REV and os.path.exists(zip_path)):
        print(f"변경 없음: WrathCombo {up_version} (배포 {version})")
        return 0

    data = fetch(src["DownloadLinkInstall"])
    src_zip = zipfile.ZipFile(io.BytesIO(data))
    names = {i.filename: i for i in src_zip.infolist()}
    print("zip 항목:", ", ".join(sorted(n for n in names if not n.endswith("/"))))

    manifest_name = None
    new_manifest = None
    for name, info in names.items():
        if "/" not in name and name.endswith(".json") and not name.endswith(".deps.json"):
            try:
                manifest = json.loads(read_entry(src_zip, info).decode("utf-8-sig"))
            except Exception:
                manifest = None
            if isinstance(manifest, dict) and manifest.get("InternalName") == INTERNAL:
                manifest["AssemblyVersion"] = version
                new_manifest = json.dumps(manifest, ensure_ascii=False, indent=2).encode("utf-8")
                manifest_name = name

    if new_manifest is None or DLL not in names:
        print(f"!! zip 안에서 매니페스트({new_manifest is not None}) 또는 {DLL}({DLL in names})을 찾지 못함", file=sys.stderr)
        return 1

    with tempfile.TemporaryDirectory() as tmp:
        out = build(up_version, tmp)

        # 원본 zip 을 다시 압축하지 않고, 빌드 결과에 같은 이름이 있는 항목만 바꿔 끼운다.
        # (puni.sh zip 은 경로 구분자가 역슬래시라 원래 이름 그대로의 파일을 만들어 zip 에 넣는다)
        files = {manifest_name: new_manifest}
        for name, info in names.items():
            if info.is_dir() or name == manifest_name:
                continue
            built = os.path.join(out, *name.replace("\\", "/").split("/"))
            if os.path.isfile(built):
                with open(built, "rb") as f:
                    files[name] = f.read()
        if DLL not in files:
            print(f"!! 빌드 결과에 {DLL} 없음", file=sys.stderr)
            return 1
        print("바꾼 항목:", ", ".join(sorted(files)))

        os.makedirs(os.path.dirname(zip_path), exist_ok=True)
        pack = os.path.join(tmp, "pack")
        os.makedirs(pack)
        out_zip = os.path.join(tmp, "out.zip")
        with open(out_zip, "wb") as f:
            f.write(data)
        for name, content in files.items():
            path = os.path.join(pack, *name.split("/"))
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "wb") as f:
                f.write(content)
        subprocess.run(["zip", "-q", "-X", out_zip, *files.keys()], cwd=pack, check=True)
        with open(out_zip, "rb") as f:
            result = f.read()
    with open(zip_path, "wb") as f:
        f.write(result)

    link = f"{RAW}/plugins/{INTERNAL}/latest.zip"
    entry = {k: v for k, v in src.items() if k not in ("DownloadLinkInstall", "DownloadLinkUpdate", "DownloadLinkTesting")}
    entry.update({
        "Name": "Wrath Combo (보즈야 전 역할)",
        "AssemblyVersion": version,
        "TestingAssemblyVersion": version,
        "IsTestingExclusive": False,
        "Punchline": "Wrath Combo — 보즈야 로스트 액션을 탱커·힐러·딜러별로 전부 쓸 수 있게 고친 사본",
        "Description": (src.get("Description") or "")
                       + f"\n\nWrath Combo {up_version} 소스에 보즈야 패치를 적용해 빌드했습니다: 보즈야 옵션을 탱커/힐러/딜러 구간으로 나누고"
                         f" 로스트 액션 전부를 옵션으로 넣었으며, 델루브룸 레기나이에서도 동작하게 고쳤습니다. 버전 {version}."
                       + "\n원본이 업데이트되면 자동으로 따라 올라갑니다. 원본 소스: https://github.com/PunishXIV/WrathCombo (BSD-3-Clause)",
        "DownloadLinkInstall": link,
        "DownloadLinkUpdate": link,
        "DownloadLinkTesting": link,
        "LastUpdate": int(time.time()),
        "UpstreamVersion": up_version,
        "PatchRev": PATCH_REV,
    })

    if current:
        entries[entries.index(current)] = entry
    else:
        entries.append(entry)

    with open(repo_path, "w", encoding="utf-8") as f:
        json.dump(entries, f, ensure_ascii=False, indent=2)
        f.write("\n")

    print(f"업데이트: WrathCombo {up_version} → 배포 {version}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
