import hashlib,os,shutil,subprocess,tempfile,sys
from pathlib import Path
R=Path(__file__).resolve().parents[1]; B=R/'baseline_5.5_delta'
env={**os.environ,'PYTHONDONTWRITEBYTECODE':'1'}
def run(base,script):
 p=subprocess.run([sys.executable,str(base/script)],env=env,capture_output=True,text=True)
 print(p.stdout.strip(),p.stderr.strip(),sep='\n')
 if p.returncode:raise SystemExit(p.returncode)
with tempfile.TemporaryDirectory() as tmp:
 t=Path(tmp)
 for ln in (B/'SHA256SUMS.txt').read_text().splitlines():
  h,n=ln.split('  ',1)
  src=next((x for x in (R/n,B/n) if x.is_file() and hashlib.sha256(x.read_bytes()).hexdigest()==h),None)
  assert src is not None,n
  dest=t/n;dest.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(src,dest)
 shutil.copyfile(B/'SHA256SUMS.txt',t/'SHA256SUMS.txt')
 run(t,'validation/run_55.py')
for f in ['validation/check_60.py','validation/test_contracts60.py']:run(R,f)
print('PASS consolidado — 152 avaliações sintéticas herdadas + 44 novos testes = 196; validadores estáticos; sem Windows real.')
