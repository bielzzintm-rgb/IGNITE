# Fase 04 — Ações Windows

Leia AGENTS.md, docs/11_STATUS.md e especificações pertinentes. Não avance se gate anterior estiver bloqueado.

## Tarefa
Implemente inventários de inicialização, debloat, serviços, privacidade, registro, disco e apps; ações suportadas por item e homologação granular. Preserve proteções e use somente mecanismos documentados.

## AC relevantes
AC06 AC07 AC08 AC09 AC10 AC11 AC12 AC13. Todos precisam de evidência aplicável; não preencher PASS fictício.

## Gate
teste individual de escopo, política, dependências, reversão e falhas em VM; candidatos sem evidência continuam desativados.

## Entrega
Diff pequeno, comandos executados, ambiente, build/test logs, estado de cada AC, issues e decisão de seguir ou bloquear. Atualize docs/11_STATUS.md. Não alterar PC hospedeiro.

## 3.1
Use AGENTS.md e MASTER_PROMPT_IGNITE.md; docs/21–33 são especificações novas, AC41–76 adicionados. Preservar código existente, marca e navegação 9 áreas, não instalar drivers de monitoramento. F19 atualização oficial candidata isolada e F20 tuning guiado; ambos devem passar gates. Revisar imagens e testes relacionados.

Implementar debloat granular, catálogo de categorias e prévia, AC44–47. Implementar F19 inventário e oferta WUA, AC48–52, sem habilitar instalação candidata sem homologação. Docs/23–24.

## Complemento 3.1
Implementar AC61–76/docs/28–33; CPU e Aplicativos separadas, parking só CPU, energia máxima CA, drivers ausentes offline, checklist e quatro temas. Usar runner de evidências Windows com fonte real.
