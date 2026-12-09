#!/usr/bin/env python3
"""Generate LiveCallTranslate logo (.ico/.png) and UI design sheet."""
from PIL import Image, ImageDraw, ImageFont
import os

ROOT = os.path.dirname(os.path.abspath(__file__))
ASSETS = os.path.join(ROOT, "assets")
os.makedirs(ASSETS, exist_ok=True)
SANS = "/usr/share/fonts/opentype/noto/NotoSansCJK-Regular.ttc"
SERIFB = "/usr/share/fonts/opentype/noto/NotoSerifCJK-Bold.ttc"

def font(size, bold=False):
    return ImageFont.truetype(SERIFB if bold else SANS, size)

def lerp(a, b, t):
    return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(3))

def gradient(size, c1, c2):
    img = Image.new("RGB", (size, size))
    px = img.load()
    for y in range(size):
        for x in range(size):
            px[x, y] = lerp(c1, c2, (x + y) / (2 * size))
    return img

def rounded_mask(size, radius):
    m = Image.new("L", (size, size), 0)
    ImageDraw.Draw(m).rounded_rectangle([0, 0, size - 1, size - 1], radius, fill=255)
    return m

def make_logo(size=1024):
    # deep teal -> blue diagonal gradient, rounded square
    base = gradient(size, (7, 89, 105), (37, 99, 235)).convert("RGBA")
    base.putalpha(rounded_mask(size, int(size * 0.225)))
    d = ImageDraw.Draw(base)
    s = size / 1024.0
    # soft highlight circle top-right
    hl = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    ImageDraw.Draw(hl).ellipse([size*0.52, -size*0.38, size*1.25, size*0.35], fill=(255, 255, 255, 36))
    hl.putalpha(Image.composite(hl.split()[3], Image.new("L", (size, size), 0), rounded_mask(size, int(size*0.225))))
    base = Image.alpha_composite(base, hl)
    d = ImageDraw.Draw(base)
    # speech bubble (white rounded rect + tail)
    bx0, by0, bx1, by1 = 190*s, 235*s, 834*s, 700*s
    d.rounded_rectangle([bx0, by0, bx1, by1], radius=150*s, fill=(255, 255, 255, 255))
    d.polygon([(360*s, 680*s), (360*s, 845*s), (545*s, 680*s)], fill=(255, 255, 255, 255))
    # sound-wave bars inside bubble, teal->blue
    heights = [150, 280, 380, 280, 150]
    bw, gap = 64*s, 46*s
    total = len(heights) * bw + (len(heights) - 1) * gap
    x = (size - total) / 2
    cy = (by0 + by1) / 2
    for i, h in enumerate(heights):
        col = lerp((13, 148, 136), (37, 99, 235), i / (len(heights) - 1)) + (255,)
        d.rounded_rectangle([x, cy - h*s/2, x + bw, cy + h*s/2], radius=bw/2, fill=col)
        x += bw + gap
    # orange accent dot (live indicator) bottom-right of bubble
    r = 62*s
    cx, cyy = 800*s, 700*s
    d.ellipse([cx-r-14*s, cyy-r-14*s, cx+r+14*s, cyy+r+14*s], fill=(255, 255, 255, 255))
    d.ellipse([cx-r, cyy-r, cx+r, cyy+r], fill=(249, 115, 22, 255))
    return base

logo = make_logo(1024)
logo.save(os.path.join(ASSETS, "logo.png"))
logo.resize((512, 512), Image.LANCZOS).save(os.path.join(ASSETS, "logo-512.png"))
logo.resize((256, 256), Image.LANCZOS).save(os.path.join(ROOT, "logo.png"))
sizes = [(16,16),(24,24),(32,32),(48,48),(64,64),(128,128),(256,256)]
logo.save(os.path.join(ROOT, "app.ico"), format="ICO", sizes=sizes)
print("logo done")

# ---------------- UI design sheet ----------------
W, H = 1800, 1120
sheet = Image.new("RGB", (W, H), (232, 238, 245))
d = ImageDraw.Draw(sheet)
d.text((60, 42), "通话同传  LiveCallTranslate  v1.1.0", font=font(44, True), fill=(15, 42, 60))
d.text((60, 102), "界面设计图 · 主界面 / 悬浮字幕窗 / 设置", font=font(26), fill=(90, 110, 130))
sheet.paste(logo.resize((110, 110), Image.LANCZOS), (W-190, 30), logo.resize((110, 110), Image.LANCZOS))

TEAL, BLUE, ORANGE = (13, 148, 136), (37, 99, 235), (249, 115, 22)
INK, MUT = (18, 38, 54), (100, 118, 135)

def card(x, y, w, h, r=22, fill=(255,255,255)):
    d.rounded_rectangle([x+4, y+8, x+w+4, y+h+8], r, fill=(205, 216, 228))
    d.rounded_rectangle([x, y, x+w, y+h], r, fill=fill)

def grad_rect(x, y, w, h, r, c1, c2):
    g = gradient(max(w, h), c1, c2).resize((w, h)).convert("RGBA")
    m = Image.new("L", (w, h), 0)
    ImageDraw.Draw(m).rounded_rectangle([0, 0, w-1, h-1], r, fill=255)
    g.putalpha(m)
    sheet.paste(g, (x, y), g)

# --- main window ---
x, y, w, h = 60, 170, 640, 880
card(x, y, w, h)
grad_rect(x, y, w, 140, 22, (7, 89, 105), BLUE)
d.rectangle([x, y+112, x+w, y+140], fill=BLUE)
lg = logo.resize((88, 88), Image.LANCZOS)
sheet.paste(lg, (x+34, y+26), lg)
d.text((x+146, y+30), "通话同传", font=font(46, True), fill=(255,255,255))
d.text((x+148, y+90), "LiveCallTranslate · 同声传译通话", font=font(22), fill=(205, 230, 245))
d.rounded_rectangle([x+w-128, y+48, x+w-34, y+90], 21, fill=(255,255,255))
d.text((x+w-112, y+56), "v1.1.0", font=font(24, True), fill=BLUE)
# mode cards (selected: gradient + orange border + badge; unselected: grey)
for i, (t, sub, on) in enumerate([("正常模式", "原声直通\n我说话对方听见", False),
                                  ("翻译模式", "中文 → 英文发过去\n对方 → 中文字幕+语音", True)]):
    cx = x + 34 + i * 296
    cy, ch = y + 164, 196
    if on:
        grad_rect(cx, cy, 276, ch, 20, TEAL, BLUE)
        d.rounded_rectangle([cx+3, cy+3, cx+273, cy+ch-3], 20, outline=ORANGE, width=6)
        tc, sc = (255,255,255), (225, 245, 250)
    else:
        d.rounded_rectangle([cx, cy, cx+276, cy+ch], 20, fill=(233, 238, 244), outline=(205, 218, 230), width=3)
        tc, sc = (90,105,120), (130,145,160)
    d.text((cx+28, cy+22), t, font=font(36, True), fill=tc)
    d.multiline_text((cx+28, cy+78), sub, font=font(22), fill=sc, spacing=8)
    badge = "✓ 当前模式 · 运行中" if on else "点此切换"
    bw = int(d.textlength(badge, font=font(21, True))) + 36
    d.rounded_rectangle([cx+28, cy+ch-54, cx+28+bw, cy+ch-14], 20,
                        fill=ORANGE if on else (215, 224, 233))
    d.text((cx+46, cy+ch-46), badge, font=font(21, True),
           fill=(255,255,255) if on else (95,110,125))
# status card (yellow = needs repair) + orange repair button inside
sy = y + 384
d.rounded_rectangle([x+34, sy, x+w-34, sy+150], 16, fill=(255, 248, 224), outline=(240, 200, 90), width=3)
d.text((x+58, sy+16), "⚠ 缺虚拟麦 VB-CABLE，点一键修复", font=font(24, True), fill=(133, 95, 0))
d.text((x+58, sy+54), "引擎：—　抓声：—", font=font(22), fill=MUT)
d.rounded_rectangle([x+58, sy+90, x+440, sy+140], 13, fill=ORANGE)
_t = "一键修复（自动检查并修复）"
d.text((x+58+(382-d.textlength(_t, font=font(23, True)))/2, sy+101), _t, font=font(23, True), fill=(255,255,255))
# volume rows
rows = [("我的声音", True, 0.8), ("网页声音给对方", False, 0.5), ("对方声音（中文）", True, 0.75)]
for i, (label, on, v) in enumerate(rows):
    ry = y + 562 + i * 56
    d.text((x+34, ry), label, font=font(25), fill=INK)
    tx = x + 300
    d.rounded_rectangle([tx, ry+2, tx+76, ry+40], 19, fill=TEAL if on else (195, 205, 215))
    kx = tx + 42 if on else tx + 6
    d.ellipse([kx, ry+7, kx+30, ry+37], fill=(255,255,255))
    sx, sw = x + 410, 160
    d.rounded_rectangle([sx, ry+16, sx+sw, ry+26], 5, fill=(220, 228, 237))
    d.rounded_rectangle([sx, ry+16, sx+int(sw*v), ry+26], 5, fill=BLUE)
    d.ellipse([sx+int(sw*v)-13, ry+8, sx+int(sw*v)+13, ry+34], fill=(255,255,255), outline=BLUE, width=3)
# level bars
for i, (label, v) in enumerate([("我的电平", 0.55), ("对方电平", 0.35)]):
    ry = y + 738 + i * 36
    d.text((x+34, ry-6), label, font=font(22), fill=MUT)
    d.rounded_rectangle([x+170, ry, x+w-34, ry+16], 8, fill=(226, 233, 240))
    grad_rect(x+170, ry, int((w-204)*v), 16, 8, TEAL, BLUE)
# bottom buttons
by = y + h - 72
for i, t in enumerate(["一键修复", "一键自检", "字幕窗", "设置"]):
    bx = x + 34 + i * 146
    fill = TEAL if i == 0 else (240, 245, 250)
    d.rounded_rectangle([bx, by, bx+134, by+54], 14, fill=fill, outline=(205, 218, 230), width=2)
    tw = d.textlength(t, font=font(24, i == 0))
    d.text((bx + (134-tw)/2, by+12), t, font=font(24, i == 0),
           fill=(255,255,255) if i == 0 else INK)

# --- subtitle window ---
x2, y2, w2 = 760, 170, 980
d.rounded_rectangle([x2+4, y2+8, x2+w2+4, y2+268], 24, fill=(205, 216, 228))
d.rounded_rectangle([x2, y2, x2+w2, y2+260], 24, fill=(13, 26, 38))
d.rounded_rectangle([x2, y2+24, x2+10, y2+236], 5, fill=ORANGE)
d.text((x2+44, y2+34), "We can deliver the equipment next Tuesday, and the", font=font(30), fill=(159, 180, 204))
d.text((x2+44, y2+76), "installation team will call you one day in advance.", font=font(30), fill=(159, 180, 204))
d.text((x2+44, y2+132), "设备下周二可以送到，安装团队会提前一天打电话。", font=font(40, True), fill=(255,255,255))
d.text((x2+44, y2+208), "● 翻译中 · Teams", font=font(22), fill=(126, 142, 163))
d.text((x2+w2-330, y2+208), "可拖动 · 双击关闭", font=font(22), fill=(126, 142, 163))

# --- settings ---
x3, y3, w3, h3 = 760, 480, 980, 570
card(x3, y3, w3, h3)
d.text((x3+40, y3+30), "设置", font=font(38, True), fill=INK)
d.text((x3+150, y3+42), "首次选一次，日常不用打开", font=font(23), fill=MUT)
items = [("翻译引擎", "Gemini Live（谷歌 Key 全包）"),
         ("谷歌 API Key", "已保存 · 本机加密  ✓"),
         ("合成声音", "拟人化（云端）"),
         ("麦克风", "自动推荐 · 有线耳麦优先"),
         ("耳机 / 扬声器", "自动推荐 · 耳机优先"),
         ("保存字幕记录", "关（默认不保存）")]
for i, (k, v) in enumerate(items):
    ry = y3 + 104 + i * 62
    d.text((x3+40, ry), k, font=font(26), fill=INK)
    d.rounded_rectangle([x3+330, ry-6, x3+w3-40, ry+44], 12, fill=(244, 248, 251), outline=(215, 225, 235), width=2)
    d.text((x3+354, ry+2), v, font=font(24), fill=(40, 70, 95))
grad_rect(x3+40, y3+h3-78, w3-80, 56, 14, TEAL, BLUE)
t = "一键测试：说话看字幕、听合成音"
tw = d.textlength(t, font=font(26, True))
d.text((x3 + (w3-tw)/2, y3+h3-64), t, font=font(26, True), fill=(255,255,255))

sheet.save(os.path.join(ASSETS, "ui-design.png"))
print("design sheet done")
