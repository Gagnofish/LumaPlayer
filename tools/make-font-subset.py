"""Rebuild the embedded UI fallback with fontTools 4.61.1 and Debian fonts-noto-cjk.

Run with --check to verify coverage without the original TTC. This is a fallback
for the application controls only. Subtitle rendering belongs to libmpv.
"""
import argparse
from io import BytesIO
from pathlib import Path
import unicodedata

from fontTools import subset
from fontTools.ttLib import TTFont

ROOT = Path(__file__).resolve().parents[1]
DEST = ROOT / "src/Luma.Compat/Fonts/LumaFallback.otf"
FAMILY = "Luma UI Fallback"
POSTSCRIPT = "LumaUIFallback-Regular"
SOURCE = Path("/usr/share/fonts/opentype/noto/NotoSansCJK-Regular.ttc")
LABELS = (
    "、。，：；！？‘’“”《》【】（）「」『』…·—–×＋－％／　"
    "简体中文 繁体中文 簡體中文 繁體中文 简中 繁中 中英双语 中英雙語"
    "英语 英語 日语 日語 韩语 韓語 国语 國語 粤语 粵語 普通话 普通話"
    "字幕文件 添加外挂字幕 新增外掛字幕 关闭字幕 關閉字幕 載入字幕檔案"
    "音轨 音軌 原声 原聲 默认 預設 提前 延后 延後 秒 重置延迟 重設延遲"
    "立体声 立體聲 环绕声 環繞聲 强制 強制 配音 导演评论 導演評論"
    "测试 測試 菜单 選單 更多选项 更多選項 声道 聲道 选择 選擇 无 無"
)


def repertoire():
    chars = set(LABELS) | {chr(i) for i in range(32, 127)}
    for project in ("Luma.Compat", "LumaPlayer", "Luma.Core"):
        for path in (ROOT / "src" / project).iterdir():
            if path.suffix in (".cs", ".xaml"):
                chars.update(path.read_text(encoding="utf-8-sig"))
    # Exclude control codes and the private-use icons provided by Windows.
    return {ord(c) for c in chars if not unicodedata.category(c).startswith("C")}


def build(source, codes):
    # Face 2 has the simplified Chinese cmap. All TTC faces share the JP CFF name.
    font = TTFont(source, fontNumber=2, recalcTimestamp=False)
    if font["name"].getDebugName(6) != "NotoSansCJKsc-Regular" or round(font["head"].fontRevision, 3) != 2.004:
        raise ValueError("Expected Noto Sans CJK SC Regular 2.004 in face 2. Review the source license before changing it.")
    options = subset.Options()
    options.name_IDs = ["*"]
    options.name_languages = ["*"]
    options.drop_tables += ["BASE", "VORG", "vhea", "vmtx", "GDEF", "GSUB", "GPOS"]
    subsetter = subset.Subsetter(options=options)
    subsetter.populate(unicodes=codes)
    subsetter.subset(font)
    replacement = {1: FAMILY, 3: "2.004;LUMA;" + POSTSCRIPT, 4: FAMILY, 6: POSTSCRIPT}
    names = font["name"]
    for record in names.names:
        if record.nameID in replacement:
            names.setName(replacement[record.nameID], record.nameID, record.platformID,
                          record.platEncID, record.langID)
    cff = font["CFF "].cff
    cff.fontNames = [POSTSCRIPT]
    top = cff.topDictIndex[0]
    top.FamilyName = FAMILY
    top.FullName = FAMILY
    for fd in top.FDArray:
        fd.FontName = POSTSCRIPT + "-" + fd.FontName.rsplit("-", 1)[-1]
    output = BytesIO()
    font.save(output)
    return output.getvalue()


def verify(data, codes):
    font = TTFont(BytesIO(data), checkChecksums=2)
    cmap = font.getBestCmap()
    missing = sorted(c for c in codes if not cmap.get(c) or font.getGlyphID(cmap[c]) == 0)
    if missing:
        raise ValueError("Missing UI characters: " + "".join(map(chr, missing)))
    cff = font["CFF "].cff
    top = cff.topDictIndex[0]
    for n in font["name"].names:
        if n.nameID in (1, 4) and n.toUnicode() != FAMILY:
            raise ValueError("Unexpected localized family name")
    if (font["name"].getDebugName(6) != POSTSCRIPT or cff.fontNames != [POSTSCRIPT]
            or top.FamilyName != FAMILY or top.FullName != FAMILY
            or any(not fd.FontName.startswith(POSTSCRIPT + "-") for fd in top.FDArray)):
        raise ValueError("Unexpected PostScript name")
    print(f"{FAMILY}: {len(codes)} UI characters covered, {len(data):,} bytes")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=SOURCE)
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    codes = repertoire()
    data = DEST.read_bytes() if args.check else build(args.source, codes)
    verify(data, codes)
    if not args.check:
        DEST.parent.mkdir(parents=True, exist_ok=True)
        DEST.write_bytes(data)
