"""生成南墙大面板（两页大书）用的精灵：线稿图（手柄、鼠标、规则图、冲刺三步、摇杆、地球、图标）和
几个只有这块面板用的 uGUI 精灵（书签、选中按钮、确认态按钮、键帽、开关轨道与圆钮、刻度三角）。

    python3 Tools/hubart/build_hub_panel_art.py

依赖：pycairo（和 build_hub_sprites.py 一样）；线稿 SVG 用本机 Playwright 自带的无头 Chromium
（chrome-headless-shell）转成带透明底的 PNG，路径不对时用环境变量 HUB_CHROME 指定。
产物：
  VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Art/Hub/Panel/<名>.png   （不生成 .meta，交给 Unity）
  Tools/hubart/hub_panel_sprites.json    每张的最大尺寸与 9-slice 边框；Editor 的 HubPanelSpritePostprocessor 据此设导入参数

线稿源文件在 Tools/hubart/panel_svg/（原型阶段的设计稿，颜色只用面板色板的 6 种）。圆角块、分隔线、刻度条、
圆章等纯色形状不用精灵，直接用 build_hub_sprites.py 的 HubRounded 染色。
"""

import glob
import json
import os
import subprocess
import sys
import tempfile

import cairo

import build_hub_sprites as base

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
SVG_DIR = os.path.join(HERE, "panel_svg")
MANIFEST = os.path.join(HERE, "hub_panel_sprites.json")
ASSET_DIR = "Assets/VRC_Katamari/Art/Hub/Panel"
OUT_DIR = os.path.join(REPO, "VRChatKatamariDanacyUnity", ASSET_DIR)

base.COLOURS.update({
    "walnut": "#6A4E36", "walnut_edge": "#4F3926",
    "warn": "#F3D9A6", "warn_edge": "#CFA860",
    "keycap": "#F5EEDD", "keycap_edge": "#B9AC8E",
    "tab": "#E2D8C2", "tab_edge": "#CFC2A5",
    "track_off": "#D8CDB3", "sage": "#88A27E", "knob": "#FBF6EA", "sub": "#6A645A",
})
C = base.COLOURS
rgb = base.rgb

# 线稿：SVG 文件 -> (精灵名, 输出像素宽, 高)。输出尺寸 = 面板上的画布毫米（1 px = 1 mm），
# 手柄和鼠标按面板上放大后的尺寸直接出图。
PICTURES = [
    ("rule_stick", "HubPic_RuleStick", 600, 400),
    ("rule_grow", "HubPic_RuleGrow", 600, 400),
    ("rule_timer", "HubPic_RuleTimer", 600, 400),
    ("rule_return", "HubPic_RuleReturn", 600, 400),
    ("dash_hold", "HubPic_DashHold", 380, 285),
    ("dash_spin", "HubPic_DashSpin", 380, 285),
    ("dash_go", "HubPic_DashGo", 380, 285),
    ("stick_both", "HubPic_StickBoth", 240, 138),
    ("stick_turn", "HubPic_StickTurn", 240, 138),
    ("stick_simple", "HubPic_StickSimple", 240, 138),
    ("vr_left", "HubPic_VrLeft", 500, 700),
    ("vr_right", "HubPic_VrRight", 500, 700),
    ("mouse", "HubPic_Mouse", 330, 482),
    ("globe", "HubPic_Globe", 140, 140),
    ("icon_vr", "HubPic_IconVr", 100, 100),
    ("icon_desk", "HubPic_IconDesk", 100, 100),
    # 选中按钮（胡桃木底）上的图标：纸米色线条（SVG 用 currentColor）
    ("icon_vr", "HubPic_IconVrOn", 100, 100, "#ECE3CF"),
    ("icon_desk", "HubPic_IconDeskOn", 100, 100, "#ECE3CF"),
]
# 输出再放大一倍存成 2x（线稿边缘更干净），Unity 里 Image 仍按画布毫米设尺寸。
SUPERSAMPLE = 2


def chrome():
    env = os.environ.get("HUB_CHROME")
    if env:
        return env
    found = glob.glob(os.path.expanduser(
        "~/.cache/ms-playwright/chromium_headless_shell-*/chrome-headless-shell-*/chrome-headless-shell"))
    if not found:
        sys.exit("no chrome-headless-shell found; set HUB_CHROME")
    return sorted(found)[-1]


def render_svg(browser, svg_name, out_path, w, h, colour="#3D3F3B"):
    svg = os.path.join(SVG_DIR, svg_name + ".svg")
    with open(svg, encoding="utf-8") as fh:
        body = fh.read()
    # 内联 SVG，拉伸到 w x h；透明底。
    page = ('<!doctype html><html><body style="margin:0;background:transparent">'
            '<div style="width:%dpx;height:%dpx;color:%s">%s</div>'
            '<style>svg{width:100%%;height:100%%;display:block}</style></body></html>' % (w, h, colour, body))
    with tempfile.NamedTemporaryFile("w", suffix=".html", delete=False, encoding="utf-8") as fh:
        fh.write(page)
        tmp = fh.name
    try:
        subprocess.run([browser, "--no-sandbox", "--disable-gpu", "--hide-scrollbars",
                        "--default-background-color=00000000",
                        "--force-device-scale-factor=%d" % SUPERSAMPLE,
                        "--window-size=%d,%d" % (w, h), "--screenshot=" + out_path, "file://" + tmp],
                       check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=60)
    finally:
        os.unlink(tmp)


# ---- cairo sprites ------------------------------------------------------------------------

def selected_button():
    """The chosen segment / platform button: walnut, sunk (same geometry as HubButtonPlain)."""
    return base.pill("walnut", "walnut_edge", "Pressed")


def armed_button():
    """The reset button after the first press ('press again'): warm gold pill."""
    return base.pill("warn", "warn_edge", "Normal")


def tab(state):
    """A book tab: rounded top corners, flat bottom, 128 x 128, 9-slice border (48, 16, 48, 48).
    Normal: oat; Highlighted: + gold outline; Pressed: darker; Selected: the page's paper colour."""
    W = H = 128
    s, c = base.surface(W, H)
    r = 40
    face = {"Selected": C["paper"], "Pressed": "#D6CBB0", "Disabled": "#D9D2C2"}.get(state, C["tab"])

    def shape(x0, y0, x1, y1, rad):
        c.new_sub_path()
        c.move_to(x0, y1)
        c.line_to(x0, y0 + rad)
        c.arc(x0 + rad, y0 + rad, rad, 3.141592653589793, 4.71238898038469)
        c.line_to(x1 - rad, y0)
        c.arc(x1 - rad, y0 + rad, rad, 4.71238898038469, 6.283185307179586)
        c.line_to(x1, y1)
        c.close_path()

    if state == "Highlighted":
        shape(2, 2, W - 2, H, r + 2)
        c.set_source_rgba(*rgb(C["gold"]))
        c.fill()
        shape(10, 10, W - 10, H, r - 6)
    else:
        shape(0, 0, W, H, r)
    c.set_source_rgba(*rgb(face))
    c.fill()
    if state != "Selected":
        c.rectangle(0, H - 10, W, 10)      # unselected tabs sit lower: a darker foot line
        c.set_source_rgba(*rgb(C["tab_edge"]))
        c.fill()
    return s, [48, 16, 48, 48]


def keycap(hot):
    """A desktop key: face with an ink outline and a thick foot, 128 x 128, border 44."""
    W = H = 128
    s, c = base.surface(W, H)
    face = C["tomato"] if hot else C["keycap"]
    base.rrect(c, 4, 18, W - 8, H - 22, 28)           # foot (shadow band)
    c.set_source_rgba(*rgb(C["keycap_edge"]))
    c.fill()
    base.rrect(c, 4, 4, W - 8, H - 22, 28)
    c.set_source_rgba(*rgb(C["ink"]))
    c.fill()
    base.rrect(c, 10, 10, W - 20, H - 34, 22)
    c.set_source_rgba(*rgb(face))
    c.fill()
    return s, [44, 44, 44, 44]


def switch_track(on):
    """A switch track 300 x 116 (drawn 1:1): ink outline, sage when on / sand when off."""
    W, H = 300, 116
    s, c = base.surface(W, H)
    base.rrect(c, 0, 0, W, H, H / 2)
    c.set_source_rgba(*rgb(C["ink"]))
    c.fill()
    base.rrect(c, 8, 8, W - 16, H - 16, (H - 16) / 2)
    c.set_source_rgba(*rgb(C["sage" if on else "track_off"]))
    c.fill()
    return s, [0, 0, 0, 0]


def switch_knob():
    """The switch's round knob 88 x 88: cream with an ink outline."""
    W = H = 88
    s, c = base.surface(W, H)
    c.arc(W / 2, H / 2, W / 2, 0, 6.283185307179586)
    c.set_source_rgba(*rgb(C["ink"]))
    c.fill()
    c.arc(W / 2, H / 2, W / 2 - 8, 0, 6.283185307179586)
    c.set_source_rgba(*rgb(C["knob"]))
    c.fill()
    return s, [0, 0, 0, 0]


def notch():
    """The small triangle under a meter that marks the default step, 36 x 26."""
    W, H = 36, 26
    s, c = base.surface(W, H)
    c.move_to(W / 2, 0)
    c.line_to(W, H)
    c.line_to(0, H)
    c.close_path()
    c.set_source_rgba(*rgb(C["sub"]))
    c.fill()
    return s, [0, 0, 0, 0]


def cairo_sprites():
    out = [("HubButtonSelected_Normal", selected_button), ("HubButtonWarn_Normal", armed_button)]
    for state in ("Normal", "Highlighted", "Pressed", "Disabled", "Selected"):
        out.append(("HubTab_" + state, lambda st=state: tab(st)))
    out.append(("HubKeycap_Normal", lambda: keycap(False)))
    out.append(("HubKeycap_Hot", lambda: keycap(True)))
    out.append(("HubSwitchTrack_Off", lambda: switch_track(False)))
    out.append(("HubSwitchTrack_On", lambda: switch_track(True)))
    out.append(("HubSwitchKnob", switch_knob))
    out.append(("HubNotch", notch))
    return out


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    entries = []
    for name, build in cairo_sprites():
        s, border = build()
        s.write_to_png(os.path.join(OUT_DIR, name + ".png"))
        entries.append({"name": name, "maxSize": 1 << (max(s.get_width(), s.get_height()) - 1).bit_length(),
                        "border": border})
    browser = chrome()
    for row in PICTURES:
        svg, name, w, h = row[:4]
        render_svg(browser, svg, os.path.join(OUT_DIR, name + ".png"), w, h, *row[4:])
        size = max(w, h) * SUPERSAMPLE
        entries.append({"name": name, "maxSize": min(2048, 1 << (size - 1).bit_length()),
                        "border": [0, 0, 0, 0]})
    with open(MANIFEST, "w", encoding="utf-8") as fh:
        json.dump({"folder": ASSET_DIR, "sprites": entries}, fh, ensure_ascii=False, indent=1)
        fh.write("\n")
    print("[hubpanelart] %d sprites -> %s; manifest %s" % (
        len(entries), os.path.relpath(OUT_DIR, REPO), os.path.relpath(MANIFEST, REPO)))


if __name__ == "__main__":
    main()
