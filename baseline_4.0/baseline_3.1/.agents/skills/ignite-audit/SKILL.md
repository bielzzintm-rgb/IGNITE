---
name: ignite-audit
description: Audita arquitetura, compatibilidade, segurança, evidências e critérios de aceitação do IGNITE antes de concluir uma fase.
---
# Auditoria por fase
Leia AGENTS.md e docs/03_SAFETY.md. Identifique os AC afetados e o diff. Revise dependências, privilégios, capability gating, logs, rollback, estados de UI e desempenho. Compare evidências com catalog/acceptance.csv. Se não houver evidência real, status NOT_RUN ou BLOCKED. Não execute mutações fora de VM aprovada. Produza relatório por ID com ambiente, commit, comando, resultado, evidência e issue. Bloqueie release diante de violação de invariante ou falha impeditiva. Atualize docs/11_STATUS.md sem inventar resultado.


## Revisão 2.0
Aplicar docs/17_FINAL_AUDIT.md; separar evidência de especificação, unidade, integração e produto. Verificar navegação, dependências e assinatura; não aprovar código não compilado. Testes sintéticos não são benchmarks.

## Regra de entrega completa — revisão 3.1
Toda entrega e revisão deve ser autocontida e substituir claramente a versão anterior. Em mudança de layout ou função, atualizar a especificação, catálogo, critérios afetados, prompts e referências visuais individuais na mesma revisão. Usar `catalog/visual_manifest.json` e `docs/14_SCREEN_MAP.md` como índice das telas. O atlas não substitui as pranchas individuais. Não reaproveitar pranchas incompatíveis de versões antigas. Antes de entregar, abrir o ZIP efetivo em pasta limpa, conferir arquivos prometidos, imagens decodificáveis, referências e hashes, executar validadores e registrar o resultado. Não declarar funcionalidade implementada a partir de protótipos. Mudanças de escopo requerem revisão de segurança e compatibilidade. Não aprovar testes que não foram executados.

## 3.1
Ver docs/27_CHANGE_AUDIT.md e AC41–76, segurança driver F19 e tuning F20, fluxos de confirmação/estado/progresso, migração da marca e integridade das pranchas. Nenhuma aprovação sem evidência; validar ZIP final extraído; revisar independentemente o código real antes da publicação.

## 3.1 — prioridade
CPU e Aplicativos guias principais. Estacionamento só CPU/Estacionamento; sem mapa/contagem/controle no Início. Máximo desempenho CA clonado R1 candidato, sem OC físico. Drivers 28/1 distintos de atualização; debloat checklist/todos elegíveis com R2 individual. Edge oficial. Quatro temas, HC do SO prevalece. Docs/28–33 e AC61–76. Sem publicação sem cinco gates e sem mutação no host.
