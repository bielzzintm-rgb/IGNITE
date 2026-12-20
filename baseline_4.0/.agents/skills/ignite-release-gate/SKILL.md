---
name: ignite-release-gate
description: Controle de execução, homologação, auditoria e entrega do IGNITE 4.0.
---
1. Registrar commit real, ambiente, AC afetados, riscos e evidência, preservar fonte/backup.
2. Gate por alteração: fonte/API/licença, capacidade, testes positivos e negativos, estado antes/depois, journal, consentimento, rollback ou limitação, matriz homologada, hardware autorizado.
3. Atualizar HANDOFF curto por fase. Revisor independente revisa diffs/linhas, segurança, IPC, update, performance, UI e compatibilidade. Não fingir independência. Corrigir e retestar.
4. Guardar logs íntegros em reports/evidence; usar resumo de falhas para economizar contexto; nunca repetir pesquisa sem necessidade ou omitir teste.
5. Aprovação somente no commit real com 110 AC por escopo. BLOCKED se ambiente indisponível; continuar trabalho desbloqueado. Proibir release sem assinatura/feed/hardware/VM/benchmark exigidos. 
