#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""gen_palette_json.py — Ж14/R7: единственный источник palette.json.

Секции выводятся из литералов C#-дерева (дословно, без ручных значений):
  canvas.light / canvas.dark  <- ThemeManager.cs, ThemePalette.Light / .Dark (фолбэк-литералы);
  menu                        <- ThemeManager.cs, ThemeMenuPalette (фолбэк-литералы GetColor);
  forms.pairs / forms.accents <- Theme.cs (Pick(FromHex(...)) и FromHex(...)).

Секции chrome / typography / metrics / animation не имеют C#-литералов в дереве
(их единственный носитель — сам palette.json; читает WPF ThemePaletteSource /
генератор словаря) — здесь они объявлены автором палитры и являются исходными.

Правка палитры: только правкой литералов C#/этих констант + перегенерацией.
Ручная правка palette.json запрещена (R7).

Запуск: python scripts/gen_palette_json.py [--root DIR] [--out FILE] [--date YYYY-MM-DD]
"""
import argparse
import datetime
import json
import os
import re
import sys

# --- именованные цвета .NET, встречающиеся в литералах ThemePalette ---
NAMED_COLORS = {
    "IndianRed": (205, 92, 92),
    "MediumSeaGreen": (60, 179, 113),
    "White": (255, 255, 255),
    "DimGray": (105, 105, 105),
}

PALETTE_VERSION = "budcad-palette-1 (canvas 2.3 бит-в-бит + INDUSTRIAL-DARK chrome)"
PALETTE_GENERATED_BY = ("scripts/gen_palette_json.py (источник: ThemeManager.cs/Theme.cs "
                        "дословно; правки ТОЛЬКО перегенерацией — Ж14/R7)")

# --- секции без C#-литералов (авторские данные палитры) ---
CHROME = {
    "dark": {
        "bgBase": "#FF0B0E13",
        "bgRaised": "#FF141922",
        "panelL1": "#FF1A2029",
        "panelL2": "#FF212A36",
        "divider": "#FF2A3543",
        "grid": "#FF1E2631",
        "textPrimary": "#FFE8EDF2",
        "textSecondary": "#FFA6B4C2",
        "textMuted": "#FF8B99A9",
        "dataCold": "#FF00B8D9",
        "dataHot": "#FFFFB300",
        "dataOk": "#FF2ECC71",
        "dataAlarm": "#FFE53935",
        "telemetryFont": "Consolas",
        "uiFont": "Segoe UI Semibold",
    },
    "light": {
        "bgBase": "#FFFFFFFF",
        "bgRaised": "#FFF7F9FA",
        "panelL1": "#FFF1F4F6",
        "panelL2": "#FFE7EBEF",
        "divider": "#FFD5DBE2",
        "grid": "#FFE2E7EC",
        "textPrimary": "#FF1B2430",
        "textSecondary": "#FF4E5A68",
        "textMuted": "#FF5A6573",
        "dataCold": "#FF007A93",
        "dataHot": "#FF9A6500",
        "dataOk": "#FF177A47",
        "dataAlarm": "#FFC62828",
        "telemetryFont": "Consolas",
        "uiFont": "Segoe UI Semibold",
    },
}

TYPOGRAPHY = {"telemetry": "Consolas", "ui": "Segoe UI Semibold", "minSetpointPt": 12, "calloutPt": 11}
METRICS = {"gap": [4, 8, 16], "radius": [4, 6], "border": 1, "selection": 2}
ANIMATION = {"microMs": [150, 200], "canDisable": True}

# --- порядок ключей canvas совпадает с порядком параметров ThemePalette ---
CANVAS_KEYS = [
    "CanvasBgTop", "CanvasBgBottom", "CanvasBgSolid",
    "GridMinor", "GridMajor", "AxisX", "AxisY",
    "ScaleBar", "ScaleBarText",
    "LabelPlate", "LabelPlateSel", "LabelFg", "LabelFgSel",
    "BendPlate", "BendFg", "InfoPlate", "InfoFg",
    "ObjectTextPrimary", "ObjectTextSecondary", "ObjectTextInfo",
    "ShadowColor", "FlowColor",
    "FormBg", "FormFg", "PanelBg", "ButtonBg", "ButtonFg",
    "InputBg", "InputFg", "InputBorder",
    "GridBg", "GridAlt", "GridHeader",
    "MenuBg", "MenuFg", "MenuHover", "LinkFg",
]

MENU_KEYS = ["bg", "fg", "itemHover", "border", "statusOk", "statusWarn", "statusError", "statusNeutral"]


def read_text(path):
    with open(path, "r", encoding="utf-8-sig") as f:
        return f.read()


def strip_line_comments(text):
    """Убирает // комментарии (в литералах ThemePalette их много)."""
    out = []
    for line in text.split("\n"):
        i = line.find("//")
        out.append(line if i < 0 else line[:i])
    return "\n".join(out)


def split_top_level(text):
    """Делит список аргументов по запятым верхнего уровня (скобки/строки учитываются)."""
    args, depth, buf = [], 0, []
    for ch in text:
        if ch == "(":
            depth += 1
        elif ch == ")":
            depth -= 1
        if ch == "," and depth == 0:
            args.append("".join(buf).strip())
            buf = []
            continue
        buf.append(ch)
    tail = "".join(buf).strip()
    if tail:
        args.append(tail)
    return args


def color_arg_to_spec(arg):
    """'Color.FromArgb(...)' / 'Color.X' -> строка палитры ('#AARRGGBB' или имя)."""
    arg = arg.strip()
    m = re.fullmatch(r"Color\.FromArgb\((.*)\)", arg, flags=re.S)
    if m:
        inner = m.group(1).strip()
        parts = split_top_level(inner)
        # alpha, NamedColor
        named = re.fullmatch(r"Color\.(\w+)", parts[-1], flags=re.S)
        if named:
            name = named.group(1)
            if name not in NAMED_COLORS:
                raise ValueError("именованный цвет не описан: " + name)
            r, g, b = NAMED_COLORS[name]
            if len(parts) == 1:
                return "#FF%02X%02X%02X" % (r, g, b)
            if len(parts) == 2:
                a = int(parts[0])
                return "#%02X%02X%02X%02X" % (a, r, g, b)
            raise ValueError("непонятный FromArgb: " + arg)
        nums = [int(p) for p in parts]
        if len(nums) == 3:
            return "#FF%02X%02X%02X" % (nums[0], nums[1], nums[2])
        if len(nums) == 4:
            return "#%02X%02X%02X%02X" % (nums[0], nums[1], nums[2], nums[3])
        raise ValueError("непонятный FromArgb: " + arg)
    m = re.fullmatch(r"Color\.(\w+)", arg, flags=re.S)
    if m and m.group(1) in NAMED_COLORS:
        return m.group(1)
    raise ValueError("неподдержанный литерал цвета: " + arg)


def parse_theme_palette(theme_manager_src):
    """Извлекает литералы ThemePalette.Light/.Dark из статического конструктора."""
    src = strip_line_comments(theme_manager_src)
    ctor_start = src.find("static ThemePalette()")
    if ctor_start < 0:
        raise ValueError("ThemeManager.cs: не найден static ThemePalette()")
    src = src[ctor_start:]
    result = {}
    for dark, marker in ((False, "new ThemePalette(false,"), (True, "new ThemePalette(true,")):
        i = src.find(marker)
        if i < 0:
            raise ValueError("ThemeManager.cs: не найден " + marker)
        start = i + len(marker)
        depth, j = 1, start
        while j < len(src) and depth > 0:
            if src[j] == "(":
                depth += 1
            elif src[j] == ")":
                depth -= 1
            j += 1
        if depth != 0:
            raise ValueError("ThemeManager.cs: не закрыта скобка " + marker)
        body = src[start:j - 1]
        args = split_top_level(body)
        if len(args) != len(CANVAS_KEYS):
            raise ValueError("ThemeManager.cs: аргументов ThemePalette %d, ожидалось %d"
                             % (len(args), len(CANVAS_KEYS)))
        result["dark" if dark else "light"] = {k: color_arg_to_spec(a) for k, a in zip(CANVAS_KEYS, args)}
    return result


def parse_menu(theme_manager_src):
    """Извлекает секцию menu из ThemeMenuPalette (фолбэк-литералы GetColor)."""
    src = theme_manager_src
    pat = re.compile(r'ThemePaletteSource\.GetColor\(\s*(Color\.FromArgb\([^)]*\))\s*,\s*"menu"\s*,\s*"(\w+)"\s*\)')
    found = {}
    for m in pat.finditer(src):
        found[m.group(2)] = color_arg_to_spec(m.group(1))
    if set(found.keys()) != set(MENU_KEYS):
        raise ValueError("ThemeManager.cs: секция menu найдена не полностью: " + str(sorted(found.keys())))
    return {k: found[k] for k in MENU_KEYS}


def parse_theme_cs(theme_cs_src):
    """Извлекает forms.pairs (Pick) и forms.accents (FromHex) из Theme.cs."""
    pairs, accents = {}, {}
    re_pair = re.compile(r"public\s+static\s+Color\s+(\w+)\s*=>\s*Pick\(\s*FromHex\(0x([0-9A-Fa-f]{6})\)\s*,\s*FromHex\(0x([0-9A-Fa-f]{6})\)\s*\)")
    re_single = re.compile(r"public\s+static\s+Color\s+(\w+)\s*=>\s*FromHex\(0x([0-9A-Fa-f]{6})\)")
    for m in re_pair.finditer(theme_cs_src):
        name = m.group(1)
        key = name[0].lower() + name[1:]
        pairs[key] = ["#FF" + m.group(2).upper(), "#FF" + m.group(3).upper()]
    for m in re_single.finditer(theme_cs_src):
        name = m.group(1)
        key = name[0].lower() + name[1:]
        accents[key] = "#FF" + m.group(2).upper()
    if not pairs or not accents:
        raise ValueError("Theme.cs: не найдены пары/акценты")
    return pairs, accents


def build(root, date_str=None):
    """Собирает объект palette.json из литералов дерева (и авторских секций)."""
    tm_path = os.path.join(root, "BUDcad_2.2", "ThemeManager.cs")
    th_path = os.path.join(root, "BUDcad_2.2", "Theme.cs")
    canvas = parse_theme_palette(read_text(tm_path))
    menu = parse_menu(read_text(tm_path))
    pairs, accents = parse_theme_cs(read_text(th_path))
    out = {
        "version": PALETTE_VERSION,
        "generatedBy": PALETTE_GENERATED_BY,
        "generated": date_str,
        "canvas": {"light": canvas["light"], "dark": canvas["dark"]},
        "menu": menu,
        "forms": {"pairs": pairs, "accents": accents},
        "chrome": {"dark": dict(CHROME["dark"]), "light": dict(CHROME["light"])},
        "typography": dict(TYPOGRAPHY),
        "metrics": {"gap": list(METRICS["gap"]), "radius": list(METRICS["radius"]),
                    "border": METRICS["border"], "selection": METRICS["selection"]},
        "animation": {"microMs": list(ANIMATION["microMs"]), "canDisable": ANIMATION["canDisable"]},
    }
    return out


def dumps(obj):
    """Канонический формат palette.json: отступ 2, без ASCII-экранирования, LF, финальный перевод строки."""
    return json.dumps(obj, ensure_ascii=False, indent=2) + "\n"


def resolve_date(candidates, obj_without_date):
    """Дата генерации: сохраняется от текущего файла палитры, если содержимое (без даты)
    не меняется, иначе — сегодняшняя. Кандидаты — целевой файл и эталон в корне:

    генерация во временный каталог (A/B-гейт, тест словаря) обязана давать ту же дату,
    что и эталон, иначе побайтовое сравнение ложно падает на неизменённой палитре."""
    for path in candidates:
        if not path or not os.path.exists(path):
            continue
        try:
            old = json.loads(read_text(path))
            old_copy = dict(old)
            old_date = old_copy.pop("generated", None)
            new_copy = dict(obj_without_date)
            new_copy.pop("generated", None)
            if old_copy == new_copy and old_date:
                return old_date
        except Exception:
            continue
    return datetime.date.today().isoformat()


def main(argv=None):
    here = os.path.dirname(os.path.abspath(__file__))
    default_root = os.path.dirname(here)
    ap = argparse.ArgumentParser(description="Генератор palette.json (Ж14/R7)")
    ap.add_argument("--root", default=default_root, help="корень дерева (где BUDcad_2.2/)")
    ap.add_argument("--out", default=None, help="куда писать (по умолчанию <root>/palette.json)")
    ap.add_argument("--date", default=None, help="дата генерации YYYY-MM-DD (по умолчанию — из файла/сегодня)")
    args = ap.parse_args(argv)

    out_path = args.out or os.path.join(args.root, "palette.json")
    obj = build(args.root, args.date)
    if args.date is None:
        # канонический эталон в корне имеет приоритет над целевым файлом: иначе генерация
        # во временный каталог после первой записи возвращала бы дату временного файла
        obj["generated"] = resolve_date([os.path.join(args.root, "palette.json"), out_path], obj)
    text = dumps(obj)
    os.makedirs(os.path.dirname(os.path.abspath(out_path)), exist_ok=True)
    with open(out_path, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)
    return 0


if __name__ == "__main__":
    sys.exit(main())
