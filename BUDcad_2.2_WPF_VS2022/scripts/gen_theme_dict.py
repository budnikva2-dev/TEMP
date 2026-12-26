#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""gen_theme_dict.py — Ж14/R7: WPF-словари тем из palette.json.

Вход:  palette.json (единственный источник цвета).
Выход: BUDcad_2.2.Wpf/Themes/Theme.Dark.xaml, Theme.Light.xaml.
Ручная правка словарей запрещена (R7): только palette.json + перегенерация.

Соответствие (chrome.<theme> -> xaml):
  bgBase/BgBase, bgRaised/BgRaised, panelL1/PanelL1, panelL2/PanelL2,
  divider/Divider, grid/GridLine, textPrimary/TextPrimary,
  textSecondary/TextSecondary, textMuted/TextMuted,
  dataCold/DataCold, dataHot/DataHot, dataOk/DataOk, dataAlarm/DataAlarm.
Статусные цвета (ColorStatus*) — по наблюдаемому соглашению файлов:
  dark  -> menu.statusOk/statusWarn/statusError/statusNeutral;
  light -> chrome.light.dataOk/dataHot/dataAlarm/textSecondary.

Запуск: python scripts/gen_theme_dict.py [--root DIR] [--out DIR]
"""
import argparse
import json
import os
import sys

THEMES = ("dark", "light")
TITLE = {"dark": "тёмная (chrome.dark)", "light": "светлая (chrome.light)"}
FILE_THEME = {"dark": "Dark", "light": "Light"}

# (xaml-суффикс, ключ chrome.<theme>)
COLOR_ORDER = [
    ("BgBase", "bgBase"),
    ("BgRaised", "bgRaised"),
    ("PanelL1", "panelL1"),
    ("PanelL2", "panelL2"),
    ("Divider", "divider"),
    ("GridLine", "grid"),
    ("TextPrimary", "textPrimary"),
    ("TextSecondary", "textSecondary"),
    ("TextMuted", "textMuted"),
    ("DataCold", "dataCold"),
    ("DataHot", "dataHot"),
    ("DataOk", "dataOk"),
    ("DataAlarm", "dataAlarm"),
]


def read_text(path):
    with open(path, "r", encoding="utf-8-sig") as f:
        return f.read()


def status_colors(palette, theme):
    """Статусные цвета словаря темы (см. шапку модуля)."""
    if theme == "dark":
        m = palette["menu"]
        return [("StatusOk", m["statusOk"]), ("StatusWarn", m["statusWarn"]),
                ("StatusError", m["statusError"]), ("StatusNeutral", m["statusNeutral"])]
    ch = palette["chrome"]["light"]
    return [("StatusOk", ch["dataOk"]), ("StatusWarn", ch["dataHot"]),
            ("StatusError", ch["dataAlarm"]), ("StatusNeutral", ch["textSecondary"])]


def render(palette, theme):
    """Строит текст словаря темы байт-в-байт по шаблону дерева."""
    ch = palette["chrome"][theme]
    lines = []
    lines.append("<!--")
    lines.append("  СГЕНЕРИРОВАНО scripts/gen_theme_dict.py из palette.json (Ж14/R7).")
    lines.append("  РУЧНАЯ ПРАВКА ЗАПРЕЩЕНА — правка только через palette.json + перегенерацию.")
    lines.append("  Тема: " + TITLE[theme] + ".")
    lines.append("-->")
    lines.append("<ResourceDictionary")
    lines.append('    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"')
    lines.append('    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">')
    lines.append("")
    lines.append('    <FontFamily x:Key="FontTelemetry">%s</FontFamily>' % ch["telemetryFont"])
    lines.append('    <FontFamily x:Key="FontUi">%s</FontFamily>' % ch["uiFont"])
    lines.append("")
    for suffix, key in COLOR_ORDER:
        lines.append('    <Color x:Key="Color%s">%s</Color>' % (suffix, ch[key]))
        lines.append('    <SolidColorBrush x:Key="Brush%s" Color="{StaticResource Color%s}" />' % (suffix, suffix))
    lines.append("")
    for suffix, value in status_colors(palette, theme):
        lines.append('    <Color x:Key="Color%s">%s</Color>' % (suffix, value))
        lines.append('    <SolidColorBrush x:Key="Brush%s" Color="{StaticResource Color%s}" />' % (suffix, suffix))
    lines.append("")
    lines.append("</ResourceDictionary>")
    return "\n".join(lines) + "\n"


def main(argv=None):
    here = os.path.dirname(os.path.abspath(__file__))
    default_root = os.path.dirname(here)
    ap = argparse.ArgumentParser(description="Генератор WPF-словарей тем из palette.json (Ж14/R7)")
    ap.add_argument("--root", default=default_root, help="корень дерева (где palette.json)")
    ap.add_argument("--out", default=None, help="каталог вывода (по умолчанию <root>/BUDcad_2.2.Wpf/Themes)")
    args = ap.parse_args(argv)

    palette_path = os.path.join(args.root, "palette.json")
    palette = json.loads(read_text(palette_path))
    out_dir = args.out or os.path.join(args.root, "BUDcad_2.2.Wpf", "Themes")
    os.makedirs(out_dir, exist_ok=True)
    for theme in THEMES:
        text = render(palette, theme)
        path = os.path.join(out_dir, "Theme.%s.xaml" % FILE_THEME[theme])
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            f.write(text)
    return 0


if __name__ == "__main__":
    sys.exit(main())
