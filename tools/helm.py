# How steady the helm was in a self test, from the traces the test writes when SAILORLOCUST_SELFTEST_TRACE names a
# folder (helm-<boat>.csv): degrees the bow and the point aimed at turned for each 100 blocks, times the helm was put
# over and times the bow swung back 3 degrees or more, a minute, on the open stretches and near the stops.
#   python tools/helm.py <trace folder> [<trace folder> ...]
import csv,glob,math,sys,os
def ang(a,b):
    d=(b-a+180)%360-180
    return d
for d in sys.argv[1:]:
    print("==",os.path.basename(d))
    for f in sorted(glob.glob(os.path.join(d,'helm-*.csv'))):
        rows=[r for r in csv.DictReader(open(f)) if r.get('speed')]
        for w,name in (('0','open'),('1','near')):
            blocks=yaw=aim=secs=0.0; taps=0; rev=0; lastsign=0; cum=0.0; ext=0.0
            prev=None
            for r in rows:
                if r['where']!=w: prev=None; continue
                t=float(r['t']);x=float(r['x']);z=float(r['z']);h=float(r['heading']);a=float(r['aim']);k=int(r['key'])
                if prev and t-prev[0]<0.5:
                    blocks+=math.hypot(x-prev[1],z-prev[2]); dh=ang(prev[3],h); yaw+=abs(dh); aim+=abs(ang(prev[4],a)); secs+=t-prev[0]
                    if k!=0 and prev[5]==0: taps+=1
                    # a swing of the bow: it comes back 3 degrees or more from where it had got to
                    cum+=dh
                    if lastsign>=0:
                        if cum>ext: ext=cum
                        elif ext-cum>=3: rev+=1; lastsign=-1; ext=cum
                    if lastsign<0:
                        if cum<ext: ext=cum
                        elif cum-ext>=3: rev+=1; lastsign=1; ext=cum
                prev=(t,x,z,h,a,k)
            if blocks<20: continue
            print("  %-22s %-4s %5d blk %5d s | bow %5.0f deg/100blk | aim %5.0f deg/100blk | helm put over %5.1f/min | bow swings (3 deg+) %5.1f/min"%(os.path.basename(f)[5:-4],name,blocks,secs,yaw*100/blocks,aim*100/blocks,taps*60/secs,rev*60/secs))
