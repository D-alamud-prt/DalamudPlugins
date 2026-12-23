#!/usr/bin/env python3
"""비공개 플러그인 저장소들의 최신 Releases zip 을 받아 plugins/ 에 넣고 repo.json 을 다시 만든다.

사용법 (gh 로그인 필요):  python3 scripts/sync.py
플러그인을 추가하려면 아래 PLUGINS 목록에 한 줄 추가한다.
"""
import io
import json
import os
import re
import subprocess
import sys
import time
import zipfile

OWNER = "D-alamud-prt"
PUBLIC_REPO = "DalamudPlugins"
RAW = f"https://raw.githubusercontent.com/{OWNER}/{PUBLIC_REPO}/main"
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

# 플러그인마다 남겨 둘 설치 파일 수
KEEP = 5

# (비공개 저장소 이름, 인스톨러에 보일 이름 — None 이면 플러그인 원래 이름)
PLUGINS = [
    ("NowOnTrick", None),  # 통합판
    ("NoSolicitingKR", None),
    ("PartyFinderPresets", None),
    ("EnergyPackFlag", None),
    ("keybound_brawler_chat", None),
    ("Stylist-ilvl-KR", "Stylist (한글·아이템 레벨 제한)"),
    ("GatherBuddyReborn-KR", "GatherBuddy Reborn (한글)"),
    ("AutoMahjongKR", None),
    ("ItemBatchUse", None),
    ("AutoDismount", None),
    ("InstantTeleport", None),
    ("EnergyPackAuto", None),
    ("-", None),  # 이동 속도 조정 (MoveSpeed) — 한글 저장소 이름을 GitHub가 "-"로 바꿈
    ("TeleportNoCast", None),  # 텔레포 캐스팅 제한 해제
]


def gh(*args, binary=False):
    out = subprocess.run(["gh", "api", *args], check=True, capture_output=True)
    return out.stdout if binary else out.stdout.decode("utf-8")


def remove_old(folder: str):
    """최근 버전 KEEP 개만 남긴다. (latest.zip 은 방식을 바꾸기 전 목록을 위한 것이라 건드리지 않음)"""
    versions = [f for f in os.listdir(folder) if re.fullmatch(r"[\d.]+\.zip", f)]
    versions.sort(key=lambda f: [int(n) for n in f[:-4].split(".")])
    for old in versions[:-KEEP]:
        os.remove(os.path.join(folder, old))


def changelog_from(body: str) -> str:
    body = (body or "").strip()
    return body[:3000]


def main():
    entries = []
    for repo, display_name in PLUGINS:
        try:
            rel = json.loads(gh(f"repos/{OWNER}/{repo}/releases/latest"))
        except subprocess.CalledProcessError:
            print(f"!! {repo}: 릴리스 없음, 건너뜀", file=sys.stderr)
            continue
        assets = [a for a in rel["assets"] if a["name"].endswith(".zip")]
        if not assets:
            print(f"!! {repo}: zip 없음, 건너뜀", file=sys.stderr)
            continue
        data = gh("-H", "Accept: application/octet-stream",
                  f"repos/{OWNER}/{repo}/releases/assets/{assets[0]['id']}", binary=True)

        with zipfile.ZipFile(io.BytesIO(data)) as z:
            names = [n for n in z.namelist() if "/" not in n and n.endswith(".json") and not n.endswith(".deps.json")]
            dlls = {n[:-4] for n in z.namelist() if "/" not in n and n.endswith(".dll")}
            manifest_name = next(n for n in names if n[:-5] in dlls)
            manifest = json.loads(z.read(manifest_name).decode("utf-8-sig"))

        internal = manifest["InternalName"]
        os.makedirs(os.path.join(ROOT, "plugins", internal), exist_ok=True)
        # 버전마다 다른 파일로 둔다. 같은 파일을 덮어쓰면, 예전 목록을 들고 있는 달라무드가
        # "목록의 버전과 파일의 버전이 다름"으로 설치를 거부한다.
        filename = f"{manifest['AssemblyVersion']}.zip"
        with open(os.path.join(ROOT, "plugins", internal, filename), "wb") as f:
            f.write(data)
        remove_old(os.path.join(ROOT, "plugins", internal))

        link = f"{RAW}/plugins/{internal}/{filename}"
        entry = dict(manifest)
        if display_name:
            entry["Name"] = display_name
        entry.update({
            "DownloadLinkInstall": link,
            "DownloadLinkUpdate": link,
            "DownloadLinkTesting": link,
            "TestingAssemblyVersion": manifest["AssemblyVersion"],
            "IsTestingExclusive": False,
            "LastUpdate": int(time.mktime(time.strptime(rel["published_at"], "%Y-%m-%dT%H:%M:%SZ"))),
            "Changelog": changelog_from(rel.get("body")),
            "AcceptsFeedback": False,
        })
        entries.append(entry)
        print(f"ok {repo}: {internal} {manifest['AssemblyVersion']}")

    # 이 스크립트가 관리하지 않는 항목(vnavmesh CN 자동 미러 등)과
    # 이번에 릴리스를 못 읽은 항목은 기존 repo.json 에 있던 그대로 남긴다.
    # (목록에서 플러그인을 빼려면 repo.json 에서 직접 지울 것)
    done = {e["InternalName"] for e in entries}
    try:
        with open(os.path.join(ROOT, "repo.json"), encoding="utf-8-sig") as f:
            for old in json.load(f):
                if old.get("InternalName") not in done:
                    entries.append(old)
                    done.add(old.get("InternalName"))
    except FileNotFoundError:
        pass

    with open(os.path.join(ROOT, "repo.json"), "w", encoding="utf-8") as f:
        json.dump(entries, f, ensure_ascii=False, indent=2)
        f.write("\n")


if __name__ == "__main__":
    main()
