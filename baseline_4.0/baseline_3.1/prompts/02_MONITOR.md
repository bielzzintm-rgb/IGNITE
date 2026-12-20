# Fase 02 — Monitoramento

Leia AGENTS.md, docs/11_STATUS.md e especificações pertinentes. Não avance se gate anterior estiver bloqueado.

## Tarefa
Implemente providers de CPU, GPU, RAM, processo, disco e estado do Windows somente leitura. Capability gating, qualidade de métrica, amostragem adaptativa, fallbacks e relatório.

## AC relevantes
AC02 AC04 AC05 AC15 AC17 AC21 AC22 AC25. Todos precisam de evidência aplicável; não preencher PASS fictício.

## Gate
comparar fonte Windows, sensores N/D, CPU híbrida, VM, sleep/resume e overhead.

## Entrega
Diff pequeno, comandos executados, ambiente, build/test logs, estado de cada AC, issues e decisão de seguir ou bloquear. Atualize docs/11_STATUS.md. Não alterar PC hospedeiro.

## 3.1
Use AGENTS.md e MASTER_PROMPT_IGNITE.md; docs/21–33 são especificações novas, AC41–76 adicionados. Preservar código existente, marca e navegação 9 áreas, não instalar drivers de monitoramento. F19 atualização oficial candidata isolada e F20 tuning guiado; ambos devem passar gates. Revisar imagens e testes relacionados.

Implementar mapa CPU e leitura de estacionamento, grupos/SMT/NUMA, AC41–43/58; docs/22. Implementar F20 read-only, AC53–54.

## Complemento 3.1
Implementar AC61–76/docs/28–33; CPU e Aplicativos separadas, parking só CPU, energia máxima CA, drivers ausentes offline, checklist e quatro temas. Usar runner de evidências Windows com fonte real.
