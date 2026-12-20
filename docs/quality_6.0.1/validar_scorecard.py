#!/usr/bin/env python3
"""Valida estrutura e evidência local; não autentica conteúdo nem homologa release."""
import argparse, collections, csv, hashlib, json, pathlib, re, sys
from decimal import Decimal
HERE=pathlib.Path(__file__).resolve().parent
def read(path):
    with path.open(encoding="utf-8-sig",newline="") as f:
        rows=list(csv.DictReader(f))
    ids=[r['id'] for r in rows]
    if len(ids)!=len(set(ids)): raise ValueError(f"IDs duplicados: {path.name}")
    return {r['id']:r for r in rows}
def evaluate(rubric, results, evidence_root):
    if set(rubric)!=set(results) or len(rubric)!=66: raise ValueError("IDs ausentes ou extras")
    agg=collections.defaultdict(lambda: {"score":Decimal(0),"total":Decimal(0),"required_missing":[],"missing":[],"invalid":[]})
    for key,q in rubric.items():
        x=results[key]; a=agg[q['dimension']]; weight=Decimal(q['weight'])
        a['total']+=weight
        status=x['status']
        if status not in {'PASS','FAIL','BLOCKED','NOT_RUN'}: raise ValueError(f"{key}: status inválido")
        valid=status=="PASS"
        if valid:
            try:
                if not all(x[k].strip() for k in ('evidence_path','evidence_sha256','environment','reviewer','commit','scope')): raise ValueError("campos ausentes")
                if not re.fullmatch(r'[0-9a-fA-F]{40}|[0-9a-fA-F]{64}',x['commit']): raise ValueError("hash Git inválido")
                rel=pathlib.Path(x['evidence_path'])
                if rel.is_absolute(): raise ValueError('caminho deve ser relativo')
                f=(evidence_root/rel).resolve()
                if not f.is_relative_to(evidence_root) or not f.is_file(): raise ValueError("evidência ausente/fora da raiz")
                with f.open('rb') as stream: digest=hashlib.file_digest(stream,'sha256').hexdigest()
                if digest.lower()!=x['evidence_sha256'].lower(): raise ValueError("SHA256 da evidência divergente")
            except (ValueError,OSError) as e:
                valid=False;a['invalid'].append(f"{key}: {e}")
        if valid: a['score']+=weight
        else:
            a['missing'].append(key)
            if q['mandatory']=='YES':a['required_missing'].append(key)
    if len(agg)!=11 or any(a['total']!=10 for a in agg.values()):raise ValueError("rubrica inválida: 11 dimensões de peso 10")
    for a in agg.values():
        a['score']=float(a['score']);a['total']=float(a['total'])
        a['status']='ABAIXO_DO_MINIMO' if a['score']<8.5 or a['required_missing'] else ('META_9_ATINGIDA' if a['score']>=9 else 'EXIGE_ACEITE_CONDICIONADO')
    ok=all(a['status']=='META_9_ATINGIDA' for a in agg.values())
    return {"dimensions":dict(agg),"mean":round(sum(a['score'] for a in agg.values())/11,3),"all_target_9":ok,"all_minimum_8_5":all(a['status']!='ABAIXO_DO_MINIMO' for a in agg.values()),"release_approved":False,"note":"Cálculo estrutural apenas. Prova deve ser analisada por revisor; verificar P0/P1, 262 AC/SRC, ambiente e gates de release, aprovação do proprietário."}
def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--results',type=pathlib.Path,default=HERE/'RESULTADOS_SCORECARD_6.0.1.csv');p.add_argument('--evidence-root',type=pathlib.Path,default=HERE/'evidence');p.add_argument('--output',type=pathlib.Path)
    args=p.parse_args()
    try:report=evaluate(read(HERE/'SCORECARD_6.0.1.csv'),read(args.results),args.evidence_root.resolve())
    except (ValueError,KeyError,OSError) as e:print(f"ERRO: {e}",file=sys.stderr);return 2
    s=json.dumps(report,ensure_ascii=False,indent=2)
    if args.output:args.output.write_text(s+'\n',encoding='utf-8')
    print(s);return 0 if report['all_minimum_8_5'] else 1
if __name__=='__main__':sys.exit(main())
