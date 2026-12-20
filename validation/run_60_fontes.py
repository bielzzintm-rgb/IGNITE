"""Regressão documental completa + revisão de fontes, sem executar anexos ou app Windows."""
import subprocess,sys,os
from pathlib import Path
R=Path(__file__).resolve().parents[1]
for name in ['check_fontes_60.py','run_60.py']:
 subprocess.run([sys.executable,str(R/'validation'/name)],check=True,env={**os.environ,'PYTHONDONTWRITEBYTECODE':'1'})
print('PASS — revisão documental de fontes e regressão das 196 avaliações sintéticas. 245 AC + 17 SRC6 continuam NOT_RUN para o produto.')
