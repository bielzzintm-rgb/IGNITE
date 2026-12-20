# Fase 05 — Gaming e benchmarks

Leia AGENTS.md, docs/11_STATUS.md e especificações pertinentes. Não avance se gate anterior estiver bloqueado.

## Tarefa
Integre plano de energia existente, perfis temporários opt-in, conflitos, restauração, PresentMon/ETW opcionais e metodologia A/B. Sem injeção, tuning de hardware ou purge.

## AC relevantes
AC03 AC14 AC15 AC16 AC22 AC28. Todos precisam de evidência aplicável; não preencher PASS fictício.

## Gate
testes de crash, encerramento, concorrência e benchmarks em hardware representativo.

## Entrega
Diff pequeno, comandos executados, ambiente, build/test logs, estado de cada AC, issues e decisão de seguir ou bloquear. Atualize docs/11_STATUS.md. Não alterar PC hospedeiro.

## Revisão 2.0
Implemente docs/15_WORKLOAD.md com adaptadores passivos e fixture offline; AC29–AC34. Compare jogo sozinho, jogo com captura local, jogo com captura + diagnóstico, depois uma mudança autorizada por vez. Não iniciar live nem configurar serviços de transmissão. Preserve proteções e recursos de terceiros. Medir overhead do coletor.

## 3.1
Use AGENTS.md e MASTER_PROMPT_IGNITE.md; docs/21–33 são especificações novas, AC41–76 adicionados. Preservar código existente, marca e navegação 9 áreas, não instalar drivers de monitoramento. F19 atualização oficial candidata isolada e F20 tuning guiado; ambos devem passar gates. Revisar imagens e testes relacionados.

## Complemento 3.1
Implementar AC61–76/docs/28–33; CPU e Aplicativos separadas, parking só CPU, energia máxima CA, drivers ausentes offline, checklist e quatro temas. Usar runner de evidências Windows com fonte real.
