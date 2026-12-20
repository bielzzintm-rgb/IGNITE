# IGNITE 5.1.1 — revisão Rede + Jogos (proposta de versão)
Extraia o ZIP dentro/ao lado do projeto real (não sobrescreva o código). Anexe apenas este ZIP e cole prompts/00_INICIAR.md, ou use MASTER_PROMPT_IGNITE_5.1.md diretamente, não os dois como tarefas separadas. Não use ZIPs/prompt antigos; estão preservados para consulta. 
- docs/01–05: arquitetura, saúde, motores, cofre/recuperação, auditoria/homologação.
- catalog/: 106 ações propostas (94 herdadas + 12), 176 critérios AC (152 herdados + 24), 183 fontes e políticas. Status NOT_RUN/approved:false até evidência real.
- assets/: 12 telas 5.1 + atlas; referências anteriores em baseline_4.0 (21 telas + atlas; base 3.1 e marca também presentes). Mockups, dados ilustrativos, não screenshots de código.
- reference/ e validation/: gerador dos catálogos, renders, modelo de contratos sintético, checks e relatórios. Não são implementação C# ou antivírus; não modificam Windows.
- baseline_5.1_preliminar: histórico e prompt auditado da 4.0. A regra antiga Defender exclusivo não é normativa; docs atuais prevalecem.
- .agents/skills: checklist de auditoria para executor; não representa plugin instalado.
Sem código real do Antigravity, Windows, hardware, certificado ou pacote ClamAV neste ambiente. Auditoria pré-release documental e de contratos; homologação real, assinatura e benchmarks pendentes. Não prometer resultados de FPS/remoção universal ou proteção residente.

## Novo nesta revisão
Rede/DNS e biblioteca/perfis Gaming. docs/07–09, assets_rede_jogos, auditoria/inventario_igust.json, catalog/network_policy.json, dns_presets.json, games_policy.json; validation/check_rede_jogos.py e test_rede_jogos.py. O RAR/BAT e binários NÃO estão no kit. Catálogo ativo prevalece; baseline_5.1_delta é histórico.
Execute validation/run_all.py para regressão de especificação antiga e nova; ver validation/RESULTADO_REDE_JOGOS.md. A homologação real continua pendente.
