#!/usr/bin/env python3
"""
Disegna l'icona del programma: un castello con le telecamere al posto dei cannoni.

    python tools/make_icon.py [file .ico] [cartella per le anteprime PNG]

Senza argomenti scrive CamelotView/CamelotView/Resources/app.ico. Serve Pillow
(`pip install pillow`). L'icona è tutta disegnata qui: nessuna immagine di terzi.
Le misure piccole (16-32) hanno un disegno più semplice, non la riduzione di quello grande.
"""
import os
import sys

from PIL import Image, ImageDraw

BLUE = (0, 120, 212, 255)        # l'accento del tema
BLUE_DARK = (0, 84, 153, 255)
STONE = (242, 242, 242, 255)
STONE_SHADE = (205, 214, 224, 255)
DARK = (30, 30, 30, 255)
LENS = (255, 107, 53, 255)       # il colore del movimento
SIZES = [16, 24, 32, 48, 64, 128, 256]
CANVAS = 1024


def camera(length, height, simple):
    """Una telecamera a tubo che guarda a destra, su un foglio trasparente più largo del necessario."""
    pad = 40
    sheet = Image.new('RGBA', (length + 2 * pad, height + 2 * pad), (0, 0, 0, 0))
    d = ImageDraw.Draw(sheet)
    x0, y0, x1, y1 = pad, pad, pad + length, pad + height
    d.rounded_rectangle((x0, y0, x1, y1), radius=height // 4, fill=DARK)
    if not simple:
        # il tettuccio parasole, un po' più lungo del corpo
        d.rounded_rectangle((x0 + length // 6, y0 - height // 6, x1 + length // 10, y0 + height // 5),
                            radius=height // 8, fill=DARK)
    r = int(height * (0.36 if simple else 0.30))
    cx, cy = x1 - int(height * 0.5), (y0 + y1) // 2
    d.ellipse((cx - r, cy - r, cx + r, cy + r), fill=LENS)
    return sheet


def paste_rotated(base, sheet, centre, angle, mirror):
    if mirror:
        sheet = sheet.transpose(Image.Transpose.FLIP_LEFT_RIGHT)
        angle = -angle
    turned = sheet.rotate(angle, resample=Image.Resampling.BICUBIC, expand=True)
    base.alpha_composite(turned, (centre[0] - turned.width // 2, centre[1] - turned.height // 2))


def merlons(d, x0, x1, top, height, count, fill):
    """I merli: denti uguali, con il primo e l'ultimo a filo dei lati."""
    width = (x1 - x0) / (2 * count - 1)
    for i in range(count):
        left = x0 + 2 * i * width
        d.rectangle((round(left), top, round(left + width), top + height), fill=fill)


def draw(simple):
    img = Image.new('RGBA', (CANVAS, CANVAS), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.rounded_rectangle((16, 16, CANVAS - 16, CANVAS - 16), radius=190, fill=BLUE)

    ground = 880
    tower_w = 230 if simple else 210
    left = (150, 150 + tower_w)
    right = (CANVAS - 150 - tower_w, CANVAS - 150)
    tower_top = 470
    wall_top = 610
    merlon = 70 if simple else 56

    # mura fra le due torri
    d.rectangle((left[1], wall_top, right[0], ground), fill=STONE_SHADE)
    merlons(d, left[1] + 10, right[0] - 10, wall_top - merlon, merlon + 2, 3 if simple else 4, STONE_SHADE)

    # torri
    for x0, x1 in (left, right):
        d.rectangle((x0, tower_top, x1, ground), fill=STONE)
        merlons(d, x0, x1, tower_top - merlon, merlon + 2, 2 if simple else 3, STONE)
        if not simple:
            cx = (x0 + x1) // 2
            d.rounded_rectangle((cx - 16, tower_top + 110, cx + 16, tower_top + 210), radius=16, fill=BLUE_DARK)

    # portone
    cx = CANVAS // 2
    half = 78 if simple else 66
    door_top = 730
    d.rectangle((cx - half, door_top, cx + half, ground), fill=BLUE_DARK)
    d.ellipse((cx - half, door_top - half, cx + half, door_top + half), fill=BLUE_DARK)

    # le telecamere al posto dei cannoni: una per torre, puntate in fuori e un po' in basso
    length, height = (330, 150) if simple else (300, 120)
    sheet = camera(length, height, simple)
    y = tower_top - merlon - height // 2 - (26 if simple else 44)
    for (x0, x1), mirror in ((left, True), (right, False)):
        cx = (x0 + x1) // 2
        if not simple:
            d.rectangle((cx - 13, y, cx + 13, tower_top - merlon + 4), fill=DARK)   # il braccio
        shift = 28 if simple else 46
        paste_rotated(img, sheet, (cx + (-shift if mirror else shift), y), -14, mirror)
    return img


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    target = sys.argv[1] if len(sys.argv) > 1 else os.path.join(
        here, '..', 'CamelotView', 'CamelotView', 'Resources', 'app.ico')
    previews = sys.argv[2] if len(sys.argv) > 2 else None

    full, simple = draw(False), draw(True)
    frames = [(simple if size <= 32 else full).resize((size, size), Image.Resampling.LANCZOS) for size in SIZES]
    frames[-1].save(target, format='ICO', sizes=[(s, s) for s in SIZES], append_images=frames[:-1])
    print('scritto', os.path.normpath(target))

    if previews:
        os.makedirs(previews, exist_ok=True)
        for size, frame in zip(SIZES, frames):
            frame.save(os.path.join(previews, 'icona-%d.png' % size))
        # un foglio con tutte le misure, su fondo chiaro e scuro, per giudicarle a colpo d'occhio
        sheet = Image.new('RGBA', (sum(SIZES) + 20 * (len(SIZES) + 1), 2 * 296), (240, 240, 240, 255))
        ImageDraw.Draw(sheet).rectangle((0, 296, sheet.width, sheet.height), fill=(32, 32, 32, 255))
        x = 20
        for size, frame in zip(SIZES, frames):
            for row in (0, 1):
                sheet.alpha_composite(frame, (x, row * 296 + (296 - size) // 2))
            x += size + 20
        sheet.save(os.path.join(previews, 'icona-tutte.png'))


if __name__ == '__main__':
    main()
