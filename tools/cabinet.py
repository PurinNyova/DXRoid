# /// script
# requires-python = ">=3.10"
# dependencies = ["UnityPy==1.25.4", "Pillow>=10"]
# ///
# SPDX-License-Identifier: GPL-3.0-only
"""Build the cabinet atlas in APK staging from the owner's original textures."""
from pathlib import Path
import sys

from PIL import Image, ImageDraw
import UnityPy


def paste(dest, image, x, y, width, height=None):
    height = height or round(width * image.height / image.width)
    dest.alpha_composite(image.resize((width, height), Image.Resampling.LANCZOS),
                         (x - width // 2, y - height // 2))


def select_key(right):
    base, mid, light = (('#b11068', '#fa2982', '#ff9acb') if right else
                        ('#0d48b7', '#008dfb', '#59f7ff'))
    key = Image.new('RGBA', (880, 704))
    draw = ImageDraw.Draw(key)
    for offset, w, r, color in [(9,80,19,'#112e89'), (0,80,19,'#112e89'), (0,80,13,'white'),
                                (0,80,7,base), (-3,68,10,mid), (-6,57,10,light), (-3,50,8,mid)]:
        points = [(440+4*x, 352+4*(y+offset)) for x,y in [(-w,-.72*w), (w,-.72*w), (0,.78*w)]]
        draw.polygon(points, color)
        draw.line(points + points[:1], color, r*8, joint='curve')
        for x,y in points:
            draw.ellipse((x-4*r,y-4*r,x+4*r,y+4*r), color)
    draw.rounded_rectangle((253,202,627,222), 10, 'white')
    return key


def frame(texture, wide):
    w,h = (2560,1600) if wide else (1600,2560)
    cx,cy = (1280,800) if wide else (800,1840)
    radius = 800 if wide else 720
    im = texture('BG_bg_00').resize((w,h))
    draw = ImageDraw.Draw(im)
    for x,sign in [(240,1), (w-240,-1)]:
        paste(im, texture('BG_bg_00'), x, h//2, 1600, h+50)
        paste(im, texture('BG_grid_00'), x, h//2, 1580, h+50)
        for y,dy in [(0,1), (h,-1)]:
            for depth,color in [(332,'white'), (301,'#83dffa'), (288,'#ff38ab')]:
                draw.polygon([(x-240*sign,y), (x+430*sign,y), (x-240*sign,y+dy*depth)],color)
            for i in range(5):
                for j in range(2):
                    a,b = x+sign*(i*32-181), y+dy*(136-i*14+j*34)
                    draw.polygon([(a,b), (a+29*sign,b-13*dy), (a+29*sign,b+16*dy), (a,b+29*dy)],
                                 '#ff8fcf' if (i+j)%2 else '#fff697')
            paste(im, texture('BG_dgob_02' if dy==1 else 'BG_dgob_00'), x-166*sign, y+dy*340, 75)
            ribbon = texture('BG_ob_02' if dy==1 else 'BG_ob_03')
            paste(im, ribbon.rotate(sign*dy*25, expand=True), x+sign*194, y+dy*104, 356)
            paste(im, texture('BG_MirrorBall_01'), x+sign*165, y+dy*147, 102)
            paste(im, texture('UI_ADV_Logo_Kira'), x+sign*91, y+dy*199, 124)

    def circle(extra):
        r = radius + extra
        return cx-r,cy-r,cx+r,cy+r

    for offset,thickness,color in [(220,5,'white'), (186,15,'#fffafc'), (147,8,'#68eeff'),
                                    (113,21,'#ff4fb5'), (93,12,'white'), (82,34,'#1446bb'),
                                    (50,26,'#42e3fb'), (32,26,'white'), (14,14,'#24369e')]:
        draw.ellipse(circle(offset), outline=color, width=thickness)
    for angle in range(0,360,4):
        draw.arc(circle(75), angle, angle+2.5, '#fff95f' if angle%12==0 else '#5eeaff', 16)
    for angle in range(0,360,45):
        draw.arc(circle(43), angle+3, angle+40, '#ff48a4', 12)
    if not wide:
        for bottom,color in [(642,'#1046ac'), (633,'white'), (622,'#28dbff'), (612,'#103c9f')]:
            inset = 42+642-bottom
            draw.rounded_rectangle((inset,-80,w-inset,bottom),48,color)
        draw.rectangle((80,0,1519,599), (0,0,0,0))
        for x,sign in [(0,1),(1600,-1)]:
            for gap,color in [(0,'#113894'), (10,'white'), (18,'#ff49b6')]:
                draw.polygon([(x,788+gap),(x+sign*495,788+gap),(x+sign*585,864),
                              (x+sign*495,940-gap),(x,940-gap)],color)
            for u in (525,570,615,660):
                draw.line([(x+sign*u,810),(x+sign*(u+44),864),(x+sign*u,918)],'white',20)
            paste(im,texture('BG_dgob_00'),x+sign*150,1094,105)
            paste(im,texture('UI_ADV_Logo_Kira'),x+sign*375,1040,133)
    for right in (False, True):
        dx = 1040 if wide else 520
        paste(im,select_key(right),cx+(dx if right else -dx),1396 if wide else 864,220)
    draw.ellipse(circle(0),(0,0,0,0))
    assert im.getpixel((cx,cy))[3] == 0 and im.getpixel((cx,100))[3] == 0
    assert im.getpixel((cx-dx,1396 if wide else 864))[:3] == (0,141,251)
    assert im.getpixel((cx+dx,1396 if wide else 864))[:3] == (250,41,130)
    return im


def build(source):
    objects = {o.peek_name(): o for o in UnityPy.load(str(source)).objects if o.type.name == 'Texture2D'}
    cache = {}

    def texture(name):
        if name not in cache:
            key = name if name.startswith('UI_') else 'UI_CMN_' + name
            cache[name] = objects[key].read().image.convert('RGBA')
        return cache[name]

    # Pixel coordinates are shared with Cabinet.Art. No device screenshots or profile data.
    sheet = Image.new('RGBA',(2048,2048))
    sheet.paste(frame(texture,True).resize((1280,800),1),(0,0))
    sheet.paste(frame(texture,False).resize((768,1229),1),(1280,0))
    draw = ImageDraw.Draw(sheet)
    draw.rounded_rectangle((0,808,445,1607),48,'#f6fcff','#103baf',9)
    draw.rounded_rectangle((13,821,432,1594),36,None,'#62eaff',5)
    for y,fill in [(849,'#0076ed'),(939,'#f72790')]:
        for w,h,color in [(201,40,'#1536a9'),(194,34,'white'),(189,29,fill)]:
            draw.polygon([(656-w+23,y-h),(656+w,y-h),(656+w-23,y+h),(656-w,y+h)],color)
        for sign in (-1,1):
            for offset in (146,161):
                x = 656+sign*offset
                draw.line((x-6,y+15,x+6,y-15),'#ffe534',6)
    paste(sheet,texture('SubBG_Game').crop((292,43,786,375)),676,1139,444,298)
    for index in range(12):
        paste(sheet,texture(f'DXRating_{index+1:02}'),1528+index%2*328,1271+index//2*72,320,63)
    for y,leader in [(1467,True),(1649,False)]:
        draw.rounded_rectangle((521,y-69,858,y+69),55,'#fff8dd' if leader else '#f5ffff','#1743ac',7)
        paste(sheet,texture('Chara_Base_01'),547,y,172)
        paste(sheet,texture('Chara_Frame_Leader' if leader else 'Chara_Frame_01'),547,y,174)
    table = texture('UI_RSL_NotesCorrTable_Base').crop((0,0,704,252))
    paste(sheet,table,1131,1483,454,486)
    # Reuse the same illuminated reader in the portrait bezel and landscape entry panel.
    reader = Image.new('RGBA',(440,420))
    face = ImageDraw.Draw(reader)
    for pad,color in [(0,'#103597'),(7,'white'),(15,'#15295f'),(25,'#14cbfa'),
                      (32,'#97ffff'),(39,'#0a1b48'),(48,'#192e60')]:
        face.rounded_rectangle((pad,pad,439-pad,419-pad),62-pad//2,color)
    for x in (78,362):
        for y in (92,258):
            dx,dy = (1 if x<220 else -1),(1 if y<180 else -1)
            face.line([(x+dx*36,y),(x,y),(x,y+dy*30)],'#76ffff',7)
    for x in range(166,275,18):
        face.rounded_rectangle((x,62,x+10,71),4,'#67fff5')
    paste(reader,texture('UI_ENT_Parts_Aime'),220,175,324)
    paste(reader,texture('UI_ENT_AimeTouch_Text_05'),220,317,212)
    sheet.alpha_composite(reader,(0,1616))
    return sheet


if __name__ == '__main__':
    source, dest = map(Path,sys.argv[1:])
    dest.mkdir(parents=True,exist_ok=True)
    build(source).save(dest/'frame.png')
