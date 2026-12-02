#!/usr/bin/env python3
"""PunishXIV/WrathCombo 소스에 보즈야 패치를 적용한다.

사용: python3 patches/wrathcombo/apply.py <WrathCombo 저장소 폴더>

하는 일
1. Bozja.cs / Bozja_Config.cs 를 이 폴더의 패치판으로 덮어쓴다.
   (탱커·힐러·딜러 구간, 로스트 액션 전부, 델루브룸 레기나이 판정 수정)
2. CustomComboPreset.cs 의 BOZJA 구간에 빠진 탱커 옵션과 힐러·딜러 옵션을 만들어 넣는다.
3. 옵션 이름·설명을 영어/한국어 리소스(resx)에 넣는다. 액션 이름은 {Action:ID} 로 적고,
   Text.cs 의 ProcessSheetLookups 를 구현해 게임 데이터(클라이언트 언어)에서 이름을 가져오게 한다.
"""
import os
import re
import shutil
import sys
from xml.sax.saxutils import escape

HERE = os.path.dirname(os.path.abspath(__file__))

ROLES = [
    # (역할 키, 루트 ID, JobInfo 역할, 영어 이름, 한국어 이름, 한국어 설명)
    ("Tank", 210000, "JobRole.Tank", "Bozja Tank", "보즈야 탱커", "탱커일 때 아래에서 켠 로스트 액션을 연계에 추가합니다."),
    ("Healer", 211000, "JobRole.Healer", "Bozja Healer", "보즈야 힐러", "힐러일 때 아래에서 켠 로스트 액션을 연계에 추가합니다. (회복 연계에는 들어가지 않고 공격 연계에 들어갑니다)"),
    ("DPS", 212000, "JobRole.All", "Bozja DPS", "보즈야 딜러", "근거리·원거리·마법 딜러일 때 아래에서 켠 로스트 액션을 연계에 추가합니다."),
]

# 옵션 순서 = 화면 순서. (키, 한국어 설명) — 키는 Bozja_Helper.cs 의 상수 이름
ACTIONS = [
    # 공격
    ("LostFocus", "전투 중 GCD 사이에 사용합니다."),
    ("LostFontOfMagic", "전투 중 효과가 없을 때 GCD 사이에 사용합니다."),
    ("LostFontOfPower", "전투 중 GCD 사이에 사용합니다."),
    ("LostSlash", "적을 대상으로 GCD 사이에 사용합니다."),
    ("LostDeath", "적을 대상으로 사용 가능할 때 사용합니다."),
    ("BannerOfNobleEnds", "전투 중 GCD 사이에 사용합니다."),
    ("BannerOfHonoredSacrifice", "전투 중 GCD 사이에 사용합니다."),
    ("BannerOfHonedAcuity", "전투 중 상위 효과(초월의 기교)가 없을 때 GCD 사이에 사용합니다."),
    ("LostFairTrade", "적을 대상으로 GCD 사이에 사용합니다."),
    ("LostFlareStar", "대상에게 효과가 없을 때 사용합니다."),
    ("LostChainspell", "전투 중 효과가 없을 때 GCD 사이에 사용합니다."),
    ("LostAssassination", "적을 대상으로 GCD 사이에 사용합니다."),
    # 방어
    ("LostManawall", "전투 중 효과가 없을 때 GCD 사이에 사용합니다."),
    ("BannerOfTirelessConviction", "전투 중 상위 효과가 없을 때 GCD 사이에 사용합니다."),
    ("BannerOfFirmResolve", "전투 중 상위 효과가 없을 때 GCD 사이에 사용합니다."),
    ("LostIncense", "전투 중 적을 대상으로 GCD 사이에 사용합니다."),
    ("LostExcellence", "전투 중 효과가 없을 때 GCD 사이에 사용합니다."),
    ("LostBloodRage", "전투 중 효과가 없을 때 GCD 사이에 사용합니다."),
    # 치유
    ("BannerOfSolemnClarity", "전투 중 상위 효과가 없을 때 GCD 사이에 사용합니다."),
    ("LostCure", "내 HP가 설정값 이하일 때 사용합니다."),
    ("LostCure2", "내 HP가 설정값 이하일 때 GCD 사이에 사용합니다."),
    ("LostCure3", "내 HP가 설정값 이하일 때 사용합니다."),
    ("LostCure4", "내 HP가 설정값 이하일 때 GCD 사이에 사용합니다."),
    ("LostArise", "대상이 전투불능이고 부활 대기 상태가 아닐 때 사용합니다."),
    ("LostSacrifice", "대상이 전투불능이고 부활 대기 상태가 아닐 때 사용합니다."),
    ("LostReraise", "리레이즈 효과가 없고 내 HP가 설정값 이하일 때 사용합니다."),
    ("LostFullCure", "전투 중 내 HP가 설정값 이하일 때 사용합니다."),
    # 강화
    ("LostSpellforge", "마법검/강철검 효과가 없을 때 사용합니다."),
    ("LostSteelsting", "마법검/강철검 효과가 없을 때 사용합니다."),
    ("LostProtect", "프로테스 효과가 없을 때 사용합니다."),
    ("LostShell", "셸 효과가 없을 때 사용합니다."),
    ("LostReflect", "효과가 없거나 남은 시간이 3초 이하일 때 사용합니다."),
    ("LostStoneskin", "전투 중 30초마다 사용합니다."),
    ("LostBravery", "효과가 없을 때 사용합니다."),
    ("LostAethershield", "전투 중 효과가 없고 내 HP가 설정값 이하일 때 GCD 사이에 사용합니다."),
    ("LostDervish", "전투 중 효과가 없을 때 GCD 사이에 사용합니다."),
    ("LostStoneskin2", "전투 중 30초마다 사용합니다."),
    ("LostProtect2", "프로테스 효과가 없을 때 사용합니다."),
    ("LostShell2", "셸 효과가 없을 때 사용합니다."),
    ("LostBubble", "효과가 없을 때 사용합니다."),
    # 전술
    ("LostStealth", "전투 중이 아닐 때 사용합니다."),
    ("LostSwift", "전투 중 효과가 없을 때 GCD 사이에 사용합니다."),
    ("LostFontOfSkill", "전투 중 GCD 사이에 사용합니다. (다른 로스트 액션 재사용 시간 초기화)"),
    ("Mimic", "전투 중 적을 대상으로 GCD 사이에 사용합니다."),
    ("LostPerception", "전투 중이 아닐 때 사용합니다."),
    ("LostImpetus", "전투 중이 아니고 이동 중일 때 사용합니다."),
    # 약화
    ("LostParalyze3", "적을 대상으로 60초마다 사용합니다."),
    ("LostBanish3", "적을 대상으로 30초마다 사용합니다."),
    ("LostDispel", "적을 대상으로 15초마다 사용합니다."),
    ("LostRendArmor", "대상에게 효과가 없을 때 GCD 사이에 사용합니다."),
    ("LostSeraphStrike", "적을 대상으로 사용 가능할 때 사용합니다."),
    ("LostBurst", "적을 대상으로 GCD 사이에 사용합니다."),
    ("LostRampage", "적을 대상으로 GCD 사이에 사용합니다."),
    # 아이템
    ("ResistancePotionKit", "내 버프에 자동 포션 효과가 없을 때 로스트 보관함에서 바로 사용합니다. (연계 버튼은 바꾸지 않음, 사용 후 60초는 다시 안 씀)"),
    ("ResistanceEtherKit", "내 버프에 자동 에테르 효과가 없을 때 로스트 보관함에서 바로 사용합니다. (연계 버튼은 바꾸지 않음, 사용 후 60초는 다시 안 씀)"),
    ("ResistanceReraiser", "내 버프에 리레이즈 효과(저항군용 리레이저·로스트 리레이즈)가 없을 때 로스트 보관함에서 바로 사용합니다. (연계 버튼은 바꾸지 않음, 사용 후 60초는 다시 안 씀)"),
]

SUBS = [
    # (키, 부모 키, 영어 이름, 한국어 이름, 한국어 설명)
    ("PowerEnds", "BannerOfNobleEnds", "Only with Lost Font of Power", "로스트 힘의 원천과 함께만",
     "로스트 힘의 원천을 방금 썼거나 그 효과가 있을 때만 사용합니다."),
    ("PowerSacrifice", "BannerOfHonoredSacrifice", "Only with Lost Font of Power", "로스트 힘의 원천과 함께만",
     "로스트 힘의 원천을 방금 썼거나 그 효과가 있을 때만 사용합니다."),
]

PRESET_CS = "WrathCombo/Combos/CustomComboPreset.cs"
BOZJA_DIR = "WrathCombo/Combos/PvE/Content/Bozja"
TEXT_CS = "WrathCombo/Window/Text.cs"
RESX = "WrathCombo/Resources/Localization/Presets/CustomComboPresets.resx"
RESX_KO = "WrathCombo/Resources/Localization/Presets/CustomComboPresets.ko.resx"


def read(path):
    with open(path, encoding="utf-8-sig") as f:
        return f.read()


def write(path, text):
    with open(path, "rb") as f:
        bom = f.read(3) == b"\xef\xbb\xbf"  # 원래 파일의 BOM 여부를 그대로 유지
    with open(path, "w", encoding="utf-8-sig" if bom else "utf-8", newline="") as f:
        f.write(text)


def action_ids(root):
    helper = read(os.path.join(root, BOZJA_DIR, "Bozja_Helper.cs"))
    block = helper.split("public static class Buffs")[0]
    return {m.group(1): int(m.group(2)) for m in re.finditer(r"(\w+)\s*=\s*(\d+)", block)}


def entry(name, value, parent=None, role="", nl="\r\n"):
    lines = ["    [Bozja]"]
    if parent:
        lines.append(f"    [ParentCombo({parent})]")
    lines.append(f"    [JobInfo(Job.ADV{', ' + role if role else ''})]")
    lines.append(f"    {name} = {value},")
    return nl.join(lines) + nl + nl


def main(root):
    ids = action_ids(root)
    missing = [k for k, _ in ACTIONS if k not in ids]
    if missing:
        sys.exit(f"!! Bozja_Helper.cs 에 없는 액션: {missing}")

    # 1. 로직 파일 덮어쓰기
    for name in ("Bozja.cs", "Bozja_Config.cs"):
        shutil.copyfile(os.path.join(HERE, name), os.path.join(root, BOZJA_DIR, name))

    # 2. 프리셋 enum
    path = os.path.join(root, PRESET_CS)
    src = read(path)
    nl = "\r\n" if "\r\n" in src else "\n"
    start = src.index("#region BOZJA ACTIONS")
    end = src.index("#region VARIANT ACTIONS")
    region = src[start:end]
    existing = set(re.findall(r"(Bozja_\w+)\s*=\s*\d+", region))
    used_ids = {int(x) for x in re.findall(r"=\s*(\d+),", src)}

    tank_extra = ""
    blocks = ""
    new_presets = []  # (프리셋 이름, 영어 이름, 영어 설명, 한국어 이름, 한국어 설명)
    for role, base, jobrole, en_root, ko_root, ko_root_desc in ROLES:
        root_name = f"Bozja_{role}"
        out = ""
        next_id = base + 1
        if root_name not in existing:
            out += entry(root_name, base, role=jobrole, nl=nl)
        new_presets.append((root_name, en_root, f"Adds the Bozja lost actions enabled below while playing a {role}.", ko_root, ko_root_desc))

        def alloc():
            nonlocal next_id
            while next_id in used_ids:
                next_id += 1
            used_ids.add(next_id)
            return next_id

        for key, ko_desc in ACTIONS:
            name = f"Bozja_{role}_{key}"
            if name not in existing:
                out += entry(name, alloc(), parent=root_name, nl=nl)
            aid = ids[key]
            new_presets.append((name, f"{{Action:{aid}}}", f"Uses {{Action:{aid}}} when available.",
                                f"{{Action:{aid}}}", ko_desc))
            for sub, parent_key, en_sub, ko_sub, ko_sub_desc in SUBS:
                if parent_key != key:
                    continue
                sname = f"Bozja_{role}_{sub}"
                if sname not in existing:
                    out += entry(sname, alloc(), parent=name, nl=nl)
                new_presets.append((sname, en_sub, en_sub + ".", ko_sub, ko_sub_desc))

        if role == "Tank":
            tank_extra = out
        else:
            blocks += f"    #region {role} (D-alamud-prt){nl}{nl}{out}    #endregion{nl}{nl}"

    # 탱커 추가분은 원본 Tank 구간 끝에, 힐러·딜러 구간은 원본의 빈 TODO 구간 자리에
    healer_at = region.index("#region Healer")
    healer_at = region.rindex(nl, 0, healer_at) + len(nl)
    tank_end = region.rindex("#endregion", 0, healer_at)
    tank_end = region.rindex(nl, 0, tank_end) + len(nl)
    outer_end = region.rindex("#endregion")
    outer_end = region.rindex(nl, 0, outer_end) + len(nl)
    region = region[:tank_end] + tank_extra + region[tank_end:healer_at] + blocks + region[outer_end:]
    write(path, src[:start] + region + src[end:])
    print(f"프리셋: 탱커 추가 {tank_extra.count(' = ')}개, 힐러·딜러 {blocks.count(' = ')}개")

    # 3. 리소스 (이미 있는 이름은 한국어 설명만 새 동작에 맞게 바꾸고, 이름은 그대로 둔다)
    for resx, lang in ((RESX, "en"), (RESX_KO, "ko")):
        rpath = os.path.join(root, resx)
        text = read(rpath)
        add = ""
        for name, en_name, en_desc, ko_name, ko_desc in new_presets:
            for suffix, value in (("_Name", en_name if lang == "en" else ko_name),
                                  ("_Desc", en_desc if lang == "en" else ko_desc)):
                key = name + suffix
                pat = re.compile(r'(<data name="' + re.escape(key) + r'" xml:space="preserve">\s*<value>)(.*?)(</value>)', re.S)
                if pat.search(text):
                    if lang == "ko" and suffix == "_Desc":
                        text = pat.sub(lambda m: m.group(1) + escape(value) + m.group(3), text, count=1)
                    continue
                add += (f'  <data name="{key}" xml:space="preserve">\n'
                        f'    <value>{escape(value)}</value>\n'
                        f'  </data>\n')
        text = text.replace("</root>", add + "</root>")
        write(rpath, text)
        print(f"리소스 {lang}: {add.count('<data ')}개 추가")

    # 4. Text.cs — {Action:ID} 를 게임 데이터의 액션 이름으로 바꾼다
    tpath = os.path.join(root, TEXT_CS)
    text = read(tpath)
    old = re.search(r"private static string ProcessSheetLookups\(this string astring\)\s*\{.*?\n        \}", text, re.S)
    if not old:
        sys.exit("!! Text.cs 에서 ProcessSheetLookups 를 찾지 못함")
    new = '''private static readonly System.Text.RegularExpressions.Regex ActionLookup = new(@"\\{Action:(\\d+)\\}");

        private static string ProcessSheetLookups(this string astring)
        {
            // D-alamud-prt 패치: {Action:ID} → 게임 클라이언트 언어의 액션 이름
            if (string.IsNullOrEmpty(astring) || !astring.Contains("{Action:"))
                return astring;
            try
            {
                var sheet = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Action>();
                return ActionLookup.Replace(astring, m =>
                    sheet.GetRowOrDefault(uint.Parse(m.Groups[1].Value)) is { } row && row.Name.ToString() is { Length: > 0 } name
                        ? name
                        : m.Value);
            }
            catch
            {
                return astring;
            }
        }'''
    text = text[:old.start()] + new + text[old.end():]
    write(tpath, text)
    print("Text.cs: ProcessSheetLookups 구현")


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit("사용법: apply.py <WrathCombo 저장소 폴더>")
    main(sys.argv[1])
