#!/usr/bin/env python3
"""Original procedural art, redraws all 40 illustrations deterministically (Pillow)."""
from pathlib import Path
from math import sin,pi
import random
from PIL import Image, ImageDraw, ImageFilter

W,H=1440,900
ROOT=Path(__file__).resolve().parents[1]/'ApprovedWeb'
# horizon, light offset, terrain shape, landmark, water, palette; curated compositions
SCENES=[
 (492,1050,'alpine','citadel',1,0),(548,890,'dune','spire',0,1),(455,320,'bowl','ruin',1,2),
 (530,1170,'mesa','bridge',0,3),(492,530,'coast','lighthouse',1,4),(552,130,'hills','tree',0,2),
 (451,705,'alpine','gate',0,4),(610,1000,'ridge','obelisk',1,5),(482,1140,'bowl','arches',1,6),
 (548,450,'hills','windmill',0,0),(473,800,'coast','citadel',1,5),(417,815,'mesa','spire',0,1),
 (555,240,'dune','gate',0,6),(531,720,'bowl','tree',1,4),(593,1150,'ridge','ruin',0,3),
 (430,390,'alpine','lighthouse',1,6),(520,945,'hills','arches',1,2),(557,356,'coast','bridge',1,0),
 (482,676,'mesa','obelisk',0,5),(489,980,'ridge','windmill',0,1)]
DAY=[
 ('536e81','e4c990','faf0bc','486362','192c2d'),('879ba8','e9b980','fff0bd','855d50','432928'),
 ('6b8580','d9c295','fbedd0','536c52','20392d'),('778aa4','f1c0ae','fff1cd','7d626d','352b43'),
 ('668ca1','cadac6','f3f5cb','467781','18323f'),('6a8197','e6baa5','ffdfc8','6b677c','362e42'),
 ('71849b','ded3aa','fff2cb','63737d','2b3c4b')]
NIGHT=[
 ('101c32','4b5974','d8eaf5','253b55','101621'),('1e1932','654b61','ffe5ae','55425d','221726'),
 ('0c2631','477268','eaf2c9','285154','11282c'),('1b1b38','685471','f4cadc','3d3856','171326'),
 ('10222f','345978','b8e3f5','274b5d','0f2a35'),('181928','654c50','f0c4aa','4c4658','231b29'),
 ('111b30','46566f','e9deca','35475b','182333')]
def rgb(s):return tuple(bytes.fromhex(s))
def mix(a,b,t):return tuple(round(x+(y-x)*t) for x,y in zip(a,b))
def ramp(w,h,a,b,c):
 im=Image.new('RGB',(w,h));d=ImageDraw.Draw(im)
 for y in range(h):
  k=y/(h-1);d.line((0,y,w,y),mix(a,b,k/.64) if k<.64 else mix(b,c,(k-.64)/.36))
 return im
def stars(d,r,y,c):
 for _ in range(175):
  x,yy=r.randrange(W),r.randrange(max(1,y-38));a=r.randint(30,140)
  d.ellipse((x,yy,x+(1 if a<128 else 3),yy+(1 if a<128 else 3)),fill=c+(a,))
def tree(d,x,y,s,c,lean=1):
 d.polygon([(x-2*s,y),(x+s,y),(x+lean*3*s,y-9*s),(x-2*s,y-9*s)],fill=c)
 for a in range(4):
  top=y-(12-a*2.7)*s; ox=x+lean*(1.9-a*.45)*s
  d.polygon([(ox,top),(ox-((a+1)*1.25)*s,top+3.4*s),(ox+((a+1)*1.52)*s,top+3.5*s)],fill=c)
def clear(d,x,y,variant,s,c,lit):
 def poly(pts,color=c):d.polygon([(x+u*s,y+v*s) for u,v in pts],fill=color)
 def rect(a,b,p,q,color=c):d.rectangle((x+a*s,y+b*s,x+p*s,y+q*s),fill=color)
 def tower(a,w,h,roof):
  rect(a,-h,a+w,1)
  if roof:poly([(a-2,-h),(a+w/2,-h-9),(a+w+2,-h)])
  else:
   for b in range(3):rect(a+b*w/3,-h-4,a+b*w/3+w/6,-h)
  for b in range(2,round(h/9)):
   if b%2==0:rect(a+w*.43,-b*9,a+w*.55,-b*9+2,lit)
 if variant=='citadel':
  rect(-35,-17,35,0)
  for a,w,h,t in [(-34,13,31,0),(-15,12,25,0),(-6,13,50,1),(13,13,35,1),(30,9,23,0)]:tower(a,w,h,t)
 elif variant in ('spire','lighthouse'):
  w,h=(12,62) if variant=='spire' else (12,34)
  poly([(-w,-1),(w,-1),(w/2,-h),(-w/2,-h)])
  poly([(-w/2-3,-h),(w/2+3,-h),(0,-h-10)])
  rect(-2,-h+2,2,-h+7,lit);rect(-4,-10,0,-6,lit)
 elif variant in ('arches','bridge','gate'):
  count=4 if variant=='bridge' else 3 if variant=='arches' else 1
  off=-11*count
  for i in range(count):
   a=off+22*i
   rect(a,-21,a+4,0);rect(a+18,-21,a+22,0)
   d.arc((x+(a+2)*s,y-27*s,x+(a+20)*s,y-9*s),180,360,fill=c,width=max(2,int(4*s)))
  rect(off,-29,off+22*count,-25)
  if variant=='gate':
   tower(-24,10,37,0);tower(14,10,33,0)
 elif variant=='ruin':
  poly([(-24,1),(-22,-29),(-15,-29),(-13,-15),(-4,-14),(0,-32),(7,-30),(10,-11),(17,-17),(24,-11),(25,1)])
  rect(-8,-10,-6,-5,lit)
 elif variant=='obelisk':
  poly([(-12,0),(12,0),(12,-4),(6,-4),(4,-42),(0,-51),(-4,-42),(-6,-4),(-12,-4)])
  rect(-1,-30,0,-18,lit)
 elif variant=='windmill':
  poly([(-12,0),(12,0),(7,-26),(-5,-27)])
  poly([(-8,-26),(8,-26),(1,-35)])
  poly([(5,-23),(-14,-38),(-11,-40),(6,-26),(20,-10),(17,-8)])
  poly([(2,-21),(-12,-9),(-14,-13),(4,-26),(17,-40),(20,-37)])
 elif variant=='tree':
  poly([(-5,0),(6,0),(2,-21),(7,-40),(3,-43),(-3,-34),(-10,-39),(-13,-36),(-4,-27)])
  for a,b,w in [(-17,-44,12),(21,-48,13),(-4,-48,15),(35,-42,8),(-29,-40,9)]:
   d.ellipse((x+(a-w)*s,y+(b-w/3)*s,x+(a+w)*s,y+(b+w/3)*s),fill=c)
def hill(r,shape,y,ampl):
 p=[];q=r.random()*2*pi;v=r.random()*2*pi; focus=r.uniform(.28,.72)
 for x in range(-10,W+20,10):
  u=x/W
  f=(sin(u*pi*r.freq+q)*.51+sin(u*pi*(r.freq+2.7)+v)*.19+sin(u*pi*15.3+q)*.07)
  if shape=='alpine': f+=abs(sin(u*8+q))**2.5*.43 + r.uniform(-.12,.13)
  if shape=='bowl': f+=abs(u-focus)*1.65
  if shape=='mesa': f=round((f+.12)*7)/7
  if shape=='dune': f=sin(u*7+q)*.5+sin(u*12+v)*.10
  if shape=='coast': f+=.7*max(0,1-u)**1.8
  if shape=='ridge': f+=.24*sin(u*39+q)*sin(u*5+v)
  p.append((x,round(y-f*ampl)))
 return p
def draw(n,night):
 hz,orb,shape,feature,water,k=SCENES[n]
 a,b,l,mid,fore=map(rgb,(NIGHT if night else DAY)[k])
 rng=random.Random((200 if night else 100)+n); rng.freq=rng.uniform(3.2,6.1)
 base=ramp(W,H,a,b,mix(b,fore,.45))
 disk_y=round(hz*(.40+rng.random()*.23));disk_x=orb; rad=rng.randint(19,47)
 sky=Image.new('RGBA',(W,H));d=ImageDraw.Draw(sky)
 if night:stars(d,rng,hz,l)
 for a0 in range(18,0,-1):
  rr=rad+a0*11
  d.ellipse((disk_x-rr,disk_y-rr,disk_x+rr,disk_y+rr),fill=l+(1+round((19-a0)*1.2),))
 base=Image.alpha_composite(base.convert('RGBA'),sky.filter(ImageFilter.GaussianBlur(12)))
 d=ImageDraw.Draw(base)
 d.ellipse((disk_x-rad,disk_y-rad,disk_x+rad,disk_y+rad),fill=l)
 if night and n%5==1:
  w=round(rad*1.04);d.ellipse((disk_x-rad+w,disk_y-rad-3,disk_x+rad+w,disk_y+rad-3),fill=mix(a,b,.30))
 clouds=Image.new('RGBA',(W,H));cd=ImageDraw.Draw(clouds)
 for i in range(70 if n%4 else 42):
  x=rng.randint(-100,W);y=rng.randint(8,hz+55)
  w=rng.randint(42,250);h=rng.randint(2,17)
  cd.ellipse((x,y,x+w,y+h),fill=mix(l,b,rng.random())+(rng.randint(6,23 if night else 34),))
 base=Image.alpha_composite(base,clouds.filter(ImageFilter.GaussianBlur(4)))
 d=ImageDraw.Draw(base)
 for i in range(5):
  h=hz+i*(19 if water else 31)+(rng.randint(-15,14))
  points=hill(rng,shape,h,142-i*15)
  c=mix(mix(a,b,.65),mid,.27+i*.132)
  d.polygon(points+[(W+20,H),(-20,H)],fill=c)
  if i in (0,1,2) and shape in ('alpine','ridge','mesa'):
   for j in range(8,135,13):
    px,py=points[j];nx,ny=points[j+6]
    d.polygon([(px,py),(px+24,py+26),(nx,ny+42),(nx+18,ny+78)],fill=mix(c,l,.18 if not night else .094))
 if water:
  y=hz+110
  for py in range(y,H):
   c=mix(mix(mid,b,.26),mix(mid,fore,.67),(py-y)/(H-y))
   d.line((0,py,W,py),fill=c)
  for _ in range(470):
   yy=rng.randrange(y,H); rr=(yy-y)/(H-y);x=rng.randrange(W)
   if rng.random()<.54:x=int(rng.gauss(disk_x,36+rr*126))
   if not (0<=x<W):continue
   c=mix(mid,l,rng.uniform(.09,.32)*(1-abs(x-disk_x)/W))
   d.line((x,yy,x+rng.randint(2,int(14+rr*65)),yy),fill=c,width=1 if rr<.76 else 2)
  bank=hill(rng,shape,y-7,29)
  d.polygon(bank+[(W+20,y+26),(-20,y+18)],fill=mix(mid,fore,.3))
 # Add a contour island/peninsula to support the landmark.
 x=int(W*(.2+.63*((n*.618)%1)));y=hz+(143 if water else 167);s=rng.uniform(2,3.8)
 crest=mix(mid,fore,.61)
 d.polygon([(x-167,y+52),(x-98,y+12),(x-51,y-2),(x+36,y-2),(x+117,y+19),(x+159,y+48),(x+156,y+54),(x-161,y+55)],fill=crest)
 clear(d,x,y,feature,s,crest,mix(mid,l,.79 if night else .45))
 for i,direction in enumerate((-1,1)):
  side=W if direction==1 else 0
  coast=[(side,H),(side,round(hz+rng.uniform(153,246)))]
  coast += [(side-direction*(j*41),min(H,round(hz+186+j*18+rng.randint(-23,27)))) for j in range(1,rng.randint(10,15))]
  coast += [(coast[-1][0],H)]
  c=fore
  d.polygon(coast,fill=c)
  chart=sorted(coast[1:-1])
  for j in range(105):
   lft,rt=chart[0][0],chart[-1][0]
   u=rng.randrange(lft,rt); top=None
   for (u1,v1),(u2,v2) in zip(chart,chart[1:]):
    if u1<=u<=u2 and u1!=u2:
     top=v1+(u-u1)*(v2-v1)/(u2-u1);break
   if top is None or top>=H:continue
   v=rng.randint(int(top),H); scale=rng.uniform(1,4.6)*(0.65+0.65*(v-hz)/(H-hz))
   if shape in ('dune','mesa') and j%5:
    d.line((u,v,u+scale*1.6,v-scale*3,u+scale*2.6,v-scale),fill=mix(c,mid,.28),width=max(1,int(scale*.55)))
   else:
    tree(d,u,v,scale,mix(c,mid,rng.uniform(.02,.23)),direction)
  for j in range(240):
   ux=rng.randint(max(0,side-235),min(W,side+235));uy=rng.randint(H-85,H)
   d.line((ux,uy,ux+rng.randint(-7,8),uy-rng.randint(3,27)),fill=mix(c,mid,rng.uniform(.03,.25)))
 # Grain and a soft vignette unify the hand-authored contours.
 texture=Image.frombytes('L',(W,H),rng.randbytes(W*H)).point([round(95+j*.26) for j in range(256)])
 rgbbase=base.convert('RGB')
 grain=Image.merge('RGB',(texture,texture,texture))
 return Image.blend(rgbbase,grain,.027 if night else .048)

if __name__=='__main__':
 for variant,isnight in [('light',False),('night',True)]:
  for i in range(len(SCENES)):
   draw(i,isnight).save(ROOT/f'w271-{variant}-{i+1:02}.webp',quality=78,method=6)
