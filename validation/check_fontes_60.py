"""Verificação estrutural e contratos documentais; não executa anexos nem código do produto."""
import csv,json,hashlib
from pathlib import Path
R=Path(__file__).resolve().parents[1]; C=R/'catalog'; B=R/'baseline_6.0_delta'
def table(n):
 with (C/n).open(encoding='utf-8',newline='') as f:return list(csv.DictReader(f))
def digest(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def main():
 old={}
 for line in (B/'SHA256SUMS.txt').read_text().splitlines():
  h,n=line.split('  ',1);old[n]=h
 assert len(old)==438
 changed={'AGENTS.md','LEIA-ME.md','MASTER_PROMPT_IGNITE_6.0.md','prompts/00_INICIAR.md'}
 for n,h in old.items():
  assert digest((B if n in changed else R)/n)==h,n
  if n in changed: assert digest(R/n)!=h,n
 print('PASS: 438 hashes baseline original; 434 arquivos preservados byte a byte, 4 versões anteriores preservadas separadamente.')
 p=json.loads((C/'source_intake_policy.json').read_text());q=table('source_intake_queue.csv');g=table('source_gates.csv')
 assert len(q)==9==len({r['source_id'] for r in q})
 inv=json.loads((R/'auditoria/anexos_60_inventory.json').read_text())
 assert q[0]['expected_sha256']=='1824761581076a7196ec120f411348235d84ba38c6ca22f0ebd6cea3413ac035' and q[0]['prior_status']=='BLOCKED_PASSWORD_REQUIRED'
 assert q[1]['expected_sha256']==inv['ps1']['sha256'] and q[1]['prior_status']=='READ_STATIC'
 assert [r['locator'].split('=')[-1] for r in q if r['type']=='video']==p['youtube']['ids']
 assert len(set(p['youtube']['ids']))==7 and all(r['prior_status']=='BLOCKED_ACCESS' for r in q[2:])
 assert len(g)==17==len({r['id'] for r in g}) and all(r['status']=='NOT_RUN' and not r['evidence'] for r in g)
 a=p['attachments']
 assert all(a[x] is False for x in ['execute','redistribute','external_upload_without_authorization','checkout_into_product_repo','password_guessing','decrypt_without_authorized_password','execute_to_reveal','secret_in_logs','path_traversal_allowed'])
 assert a['allowlist_only'] and len(a['allowed_pack_text_entries'])==4 and a['max_total_bytes']==4*a['max_entry_bytes']
 assert p['all_product_policies_preserved'] and not p['approval']['source_read_is_product_validation'] and not p['approval']['blocked_sources_enable_actions']
 assert len(table('acceptance.csv'))==245 and len(json.loads((C/'actions.json').read_text())['actions'])==127
 for f in ['source_evidence_template.csv','source_inventory_template.csv','library_review_template.csv']:assert not table(f)
 for f in ['docs/22_INGESTAO_FONTES_E_ANEXOS.md','docs/23_AGENTES_CURADORIA_BIBLIOTECAS.md','docs/24_GATE_EVIDENCIAS_E_AUDITORIA.md','.agents/skills/ignite-source-intake/SKILL.md','.agents/skills/ignite-library-audit/SKILL.md']:assert (R/f).is_file()
 for f in ['AGENTS.md','MASTER_PROMPT_IGNITE_6.0.md','prompts/00_INICIAR.md']:
  t=(R/f).read_text();assert 'run_60_fontes.py' in t and 'SRC6' in t and 'BLOCKED' in t
 disallowed={'.exe','.dll','.sys','.bat','.cmd','.ps1','.psm1','.rar'}
 assert {x.relative_to(R).as_posix() for x in R.rglob('*') if x.is_file() and x.suffix.lower() in disallowed}=={'baseline_4.0/baseline_3.1/scripts/Invoke-ReleaseEvidence.ps1'}
 print('PASS: 9 fontes, 7 links únicos, 17 gates pendentes, 3 templates, 2 novas skills documentais, política preservada, sem anexos no kit.')
if __name__=='__main__':main()
