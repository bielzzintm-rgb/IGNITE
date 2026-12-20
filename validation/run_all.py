"""Validate exact restored 5.1 baseline, then current active extension. No Windows operation."""
import hashlib,os,shutil,subprocess,tempfile,sys
from pathlib import Path
R=Path(__file__).resolve().parents[1]; B=R/'baseline_5.1_delta'
env={**os.environ,'PYTHONDONTWRITEBYTECODE':'1'}
def run(base,script):
 p=subprocess.run([sys.executable,str(base/script)],env=env,capture_output=True,text=True,check=True)
 print(script, (p.stdout.strip() or p.stderr.strip()).splitlines()[-1])
with tempfile.TemporaryDirectory() as tmp:
 t=Path(tmp)
 for ln in (B/'SHA256SUMS.txt').read_text().splitlines():
  h,n=ln.split('  ',1)
  opts=[R/n,B/n]
  if n=='prompts/00_INICIAR.md':opts.insert(0,B/'PROMPT_HISTORICO.md')
  source=next(x for x in opts if x.is_file() and hashlib.sha256(x.read_bytes()).hexdigest()==h)
  dest=t/n;dest.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(source,dest)
 shutil.copyfile(B/'SHA256SUMS.txt',t/'SHA256SUMS.txt')
 for f in ['validation/check_kit.py','validation/test_contracts51.py','validation/test_negative_gates51.py','baseline_4.0/validation/check_kit.py','baseline_4.0/validation/test_contracts_v4.py','baseline_4.0/validation/test_negative_gates.py']:run(t,f)
for f in ['validation/check_rede_jogos.py','validation/test_rede_jogos.py']:run(R,f)
print('PASS — 90 avaliações sintéticas herdadas + 22 novas = 112; validadores estáticos; sem Windows real.')
