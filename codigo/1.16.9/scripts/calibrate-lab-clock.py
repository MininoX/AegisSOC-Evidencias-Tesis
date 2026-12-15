#!/usr/bin/env python3
"""Bound collector UTC minus observer UTC by SSH round-trip intervals."""
import argparse,datetime,json,subprocess,time
from pathlib import Path
p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True);a=p.parse_args()
rows=[]
for _ in range(8):
 t0=time.time();remote=float(subprocess.check_output(['ssh','-o','BatchMode=yes','-o','ConnectTimeout=5','minino@192.168.254.5',"python3 -c 'import time; print(time.time())'"],text=True));t1=time.time()
 rows.append({'observer_start_epoch':t0,'source_epoch':remote,'observer_end_epoch':t1,'round_trip_seconds':t1-t0,'collector_minus_observer_seconds_bounds':[remote-t1,remote-t0]})
best=min(rows,key=lambda x:x['round_trip_seconds'])
value={'generated_utc':datetime.datetime.now(datetime.timezone.utc).isoformat(),'method':'Source timestamp falls between observer request start and response end. Offset bounds include transport and scheduling; no symmetry assumption.','collector_minus_observer_seconds_bounds':best['collector_minus_observer_seconds_bounds'],'samples':rows,'limitations':['No clock adjustments during a trial are assumed; repeat after the series to inspect drift.','These bounds are not a statistical confidence interval.']}
with a.output.open('x') as f:a.output.chmod(0o600);json.dump(value,f,indent=2)
print(json.dumps({'offset_bounds_seconds':value['collector_minus_observer_seconds_bounds'],'minimum_round_trip_seconds':best['round_trip_seconds']}))
