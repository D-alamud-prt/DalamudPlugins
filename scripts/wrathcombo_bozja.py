#!/usr/bin/env python3
"""Wrath Combo(puni.sh)의 새 버전을 받아, 보즈야 옵션을 힐러·딜러도 쓰게 패치한 사본을 이 저장소에 올린다.

왜: Wrath Combo의 보즈야 기술 로직(Bozja.TryGetBozjaAction)은 탱커 분기에만 내용이 있고
    힐러·딜러 분기는 비어 있다. 그래서 "보즈야 탱커" 옵션을 켜도 탱커가 아니면 아무것도 안 쓴다.
    WrathCombo.dll에서 그 메서드의 역할 판정 결과만 '탱커'로 고정해서, 같은 옵션이 모든 역할에 적용되게 한다.
    (ko 리소스의 옵션 이름도 "보즈야 (모든 역할)"로 바꾼다.) → tools/WrathPatcher 참고

    원본과 내부 이름이 같으므로(설정 그대로 유지) Questionable 사본처럼 버전 앞자리에 100을 더한다.
    (1.0.4.28 → 101.0.4.28xx, xx = PATCH_REV)

GitHub Actions(.github/workflows/wrathcombo-bozja.yml)가 3시간마다 실행한다. .NET 8 SDK가 필요하다.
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
DLL = "WrathCombo.dll"
KO_RES = "ko/WrathCombo.resources.dll"
BUMP = 100
# 패치 내용을 바꾸면 이 숫자를 올린다 → 같은 원본 버전이라도 다시 만들고, 버전 끝자리에 반영돼 인게임 업데이트가 뜬다
PATCH_REV = 3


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


def run_patcher(src_zip: zipfile.ZipFile, dll: bytes, ko: bytes | None) -> tuple[bytes, bytes | None]:
    with tempfile.TemporaryDirectory() as tmp:
        refs = os.path.join(tmp, "refs")
        for info in src_zip.infolist():  # 같이 들어있는 ECommons 등 참조 DLL
            if info.is_dir():
                continue
            path = os.path.join(refs, *info.filename.split("/"))
            os.makedirs(os.path.dirname(path), exist_ok=True)
            try:
                content = read_entry(src_zip, info)
            except RuntimeError as e:
                print(f"참조용 압축 해제 건너뜀: {e}")
                continue
            with open(path, "wb") as f:
                f.write(content)
        args = [os.path.join(tmp, "in.dll"), os.path.join(tmp, "out.dll")]
        with open(args[0], "wb") as f:
            f.write(dll)
        if ko is not None:
            args += [os.path.join(tmp, "in.ko.dll"), os.path.join(tmp, "out.ko.dll")]
            with open(args[2], "wb") as f:
                f.write(ko)
        ref_dirs = [refs] + [d for d in os.environ.get("DALAMUD_DIR", "").split(os.pathsep) if d]
        env = dict(os.environ, WRATH_REF_DIRS=os.pathsep.join(ref_dirs))
        project = os.path.join(ROOT, "tools", "WrathPatcher")
        subprocess.run(["dotnet", "run", "-c", "Release", "--project", project, "--", *args], check=True, env=env)
        with open(args[1], "rb") as f:
            new_dll = f.read()
        new_ko = None
        if ko is not None:
            with open(args[3], "rb") as f:
                new_ko = f.read()
        return new_dll, new_ko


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

    # puni.sh zip 은 경로 구분자가 역슬래시(ko\\WrathCombo.resources.dll)라서 정규화해서 찾고, 원래 이름 그대로 바꿔 끼운다
    ko_name = next((n for n in names if n.replace("\\", "/") == KO_RES), None)
    ko = read_entry(src_zip, names[ko_name]) if ko_name else None
    if ko is None:
        print(f"{KO_RES} 없음 — 옵션 이름은 바꾸지 않음")
    new_dll, new_ko = run_patcher(src_zip, read_entry(src_zip, names[DLL]), ko)

    # 원본 zip 을 다시 압축하지 않고 바꾼 항목만 끼워 넣는다 (나머지는 바이트 그대로).
    os.makedirs(os.path.dirname(zip_path), exist_ok=True)
    with tempfile.TemporaryDirectory() as tmp:
        out_zip = os.path.join(tmp, "out.zip")
        with open(out_zip, "wb") as f:
            f.write(data)
        files = {DLL: new_dll, manifest_name: new_manifest}
        if new_ko is not None:
            files[ko_name] = new_ko
        for name, content in files.items():
            path = os.path.join(tmp, *name.split("/"))  # 역슬래시 이름은 그 이름 그대로의 파일로 만든다
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "wb") as f:
                f.write(content)
        subprocess.run(["zip", "-q", "-X", out_zip, *files.keys()], cwd=tmp, check=True)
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
        "Punchline": "Wrath Combo — 보즈야 기술 옵션을 힐러·딜러도 쓰게 고친 사본",
        "Description": (src.get("Description") or "")
                       + f"\n\npuni.sh의 Wrath Combo {up_version}에서 보즈야 기술 로직의 역할 판정과 델루브룸 레기나이 지역 판정을 고쳐"
                         f" '보즈야 탱커' 옵션이 힐러·딜러에도 적용되게 했고(옵션 이름: 보즈야 (모든 역할)), 버전 번호를 {version}으로 올렸습니다."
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
