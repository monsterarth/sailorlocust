# Draws each coming in of each boat of a self test, one picture each (needs Pillow), from the tracks the test writes
# when SAILORLOCUST_SELFTEST_TRACE names a folder (track-<boat>.csv) and the test's server log (for where the piers
# are): the way the boat went, its hull every 5 s, where it waited and where it backed off.
#   python tools/plot.py <trace folder> <server-main.log> <folder for the pictures> [port|docking|approach]
import csv,glob,math,os,re,sys
from PIL import Image,ImageDraw
trace,log,out=sys.argv[1:4]; mode=sys.argv[4] if len(sys.argv)>4 else 'port'
os.makedirs(out,exist_ok=True)
txt=open(log,encoding='utf-8',errors='replace').read()
rects=[]; posts=[]
if mode=='port':
    m=re.search(r'three T-piers of \S+ at (\d+),(\d+)',txt); x0,z0=int(m.group(1)),int(m.group(2))
    rects.append((x0-3,z0-4,x0-1,z0+30))
    for i in range(3):
        zc=z0+i*12; rects.append((x0,zc-1,x0+27,zc+1)); rects.append((x0+28,zc-3,x0+30,zc+3)); posts.append((x0+30,zc,'Capital'))
    posts.append((x0+14,z0+1,'Slip'))
    view=(x0-8,z0-45,x0+110,z0+70)
else:
    m=re.search(r'piers of \S+ at (\d+),(\d+)',txt); x0,z0=int(m.group(1)),int(m.group(2))
    rects+= [(x0-2,z0-2,x0-1,z0+26),(x0,z0,x0+17,z0+4),(x0,z0+20,x0+17,z0+24)]
    posts+= [(x0+17,z0+2,'Head'),(x0+9,z0+20,'Side')]
    view=(x0-8,z0-45,x0+100,z0+70)
m=re.search(r'buoy Far at (\d+),(\d+)',txt)
buoy=(int(m.group(1)),int(m.group(2))) if m else None
K=9
def P(x,z): return ((x-view[0])*K,(z-view[1])*K)
COL={'sailing':(40,90,200),'giveway':(230,140,0),'berth':(230,140,0),'waitarea':(230,140,0),'leaving':(0,150,70),'waiting':(120,120,120),'waitturn':(120,120,120)}
def hull(d,x,z,vx,vz,hl,hw,color,width=1):
    l=math.hypot(vx,vz) or 1; ax,az=vx/l,vz/l
    pts=[P(x+ax*a+az*c, z+az*a-ax*c) for a,c in ((hl,hw),(hl,-hw),(-hl,-hw),(-hl,hw))]
    d.polygon(pts,outline=color,width=width)
summary=[]
for f in sorted(glob.glob(os.path.join(trace,'track-*.csv'))):
    name=os.path.basename(f)[6:-4]
    rd=csv.reader(open(f)); head=next(rd)
    hl=float(head[-2].split('=')[1]); hw=float(head[-1].split('=')[1])
    rows=[]
    for r in rd:
        if len(r)<10: continue
        st=r[6].split('|'); rows.append(dict(t=float(r[0]),x=float(r[1]),z=float(r[2]),vx=float(r[3]),vz=float(r[4]),sign=int(r[5]),st=st[0].replace('status-',''),to=st[1] if len(st)>1 else '',ph=int(r[7]),bo=r[8]=='1',helm=float(r[9])))
    # comings in: from the last time it was bound for a dock from afar to the moment it is tied
    segs=[]; cur=[]
    for r in rows:
        tied=r['st'] in('waiting','waitturn')
        bound=r['to'] not in('Far','') and not tied
        if bound: cur.append(r)
        elif cur:
            if tied: segs.append(cur)
            cur=[]
    if cur: segs.append(cur+[None])
    for n,seg in enumerate(segs):
        unfinished=seg[-1] is None
        if unfinished: seg=seg[:-1]
        if len(seg)<8: continue
        # the part within 55 blocks of where it ends
        ex,ez=seg[-1]['x'],seg[-1]['z']
        k=0
        for i,r in enumerate(seg):
            if math.hypot(r['x']-ex,r['z']-ez)>(75 if mode=='approach' else 55): k=i
        seg=seg[k:]
        img=Image.new('RGB',(int((view[2]-view[0])*K),int((view[3]-view[1])*K)),(214,232,244)); d=ImageDraw.Draw(img)
        for (a,b,c,e) in rects: d.rectangle([P(a,b),P(c+1,e+1)],fill=(150,110,70))
        for (px,pz,nm) in posts: d.rectangle([P(px,pz),P(px+1,pz+1)],fill=(200,30,30)); d.text(P(px-6,pz-2.2),nm,fill=(120,0,0))
        if buoy: d.ellipse([P(buoy[0]-.5,buoy[1]-.5),P(buoy[0]+1.5,buoy[1]+1.5)],fill=(220,30,30)); d.text(P(buoy[0]+2,buoy[1]),'Far',fill=(120,0,0))
        # the other boats where they were when this one came to rest
        tend=seg[-1]['t']
        for g in glob.glob(os.path.join(trace,'track-*.csv')):
            if g==f: continue
            rd2=csv.reader(open(g)); h2=next(rd2); ohl=float(h2[-2].split('=')[1]); ohw=float(h2[-1].split('=')[1]); last=None
            for r in rd2:
                if len(r)<10: continue
                if float(r[0])>tend: break
                last=r
            if last: hull(d,float(last[1]),float(last[2]),float(last[3]),float(last[4]),ohl,ohw,(170,170,170),1)
        turned=0; dist=0; backs=0; still=0; prev=None; nextHull=seg[0]['t']
        for r in seg:
            col=(220,0,0) if r['bo'] else COL.get(r['st'],(0,0,0))
            if prev and math.hypot(r['x']-prev['x'],r['z']-prev['z'])>5: prev=None
            if prev:
                d.line([P(prev['x'],prev['z']),P(r['x'],r['z'])],fill=col,width=3)
                a0=math.atan2(prev['vz'],prev['vx']); a1=math.atan2(r['vz'],r['vx']); da=(a1-a0+math.pi)%(2*math.pi)-math.pi
                turned+=abs(math.degrees(da)); st=math.hypot(r['x']-prev['x'],r['z']-prev['z']); dist+=st
                if st<0.02: still+=r['t']-prev['t']
                if r['bo'] and not prev['bo']: backs+=1
            if r['t']>=nextHull:
                hull(d,r['x'],r['z'],r['vx'],r['vz'],hl,hw,col,1)
                bx,bz=-r['vx']*r['sign'],-r['vz']*r['sign']; l=math.hypot(bx,bz) or 1
                d.line([P(r['x'],r['z']),P(r['x']+bx/l*hl,r['z']+bz/l*hl)],fill=col,width=1)
                d.text(P(r['x']+1,r['z']+1),str(int(r['t']-seg[0]['t'])),fill=(60,60,60)); nextHull=r['t']+5
            prev=r
        hull(d,seg[-1]['x'],seg[-1]['z'],seg[-1]['vx'],seg[-1]['vz'],hl,hw,(0,0,0),3)
        secs=seg[-1]['t']-seg[0]['t']; start=math.hypot(seg[0]['x']-ex,seg[0]['z']-ez)
        line="%s #%d to %s%s: %d s for the last %d blocks (%.0f sailed), turned %d deg, backed off %d time(s), %d s at a stand"%(name,n+1,seg[-1]['to'] or '?',' (NOT TIED)' if unfinished else '',secs,start,dist,turned,backs,still)
        d.text((8,8),line,fill=(0,0,0)); d.text((8,22),'blue under way, orange waiting for another boat, red backing off; numbers are seconds; hull drawn every 5 s',fill=(60,60,60))
        fn=os.path.join(out,"%s-%d.png"%(name,n+1)); img.save(fn); summary.append(line)
print("\n".join(summary))
