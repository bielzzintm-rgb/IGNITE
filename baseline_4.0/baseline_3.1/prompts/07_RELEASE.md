# Fase 07 — Distribuição

Leia AGENTS.md, docs/11_STATUS.md e especificações pertinentes. Não avance se gate anterior estiver bloqueado.

## Tarefa
Empacote RIDs homologados, licenças, SBOM, hashes, assinatura quando pública, teste instalação/update/uninstall, guia de suporte e limites. Não declarar executável pronto se build não existir.

## AC relevantes
AC23 AC24 AC25 AC27. Todos precisam de evidência aplicável; não preencher PASS fictício.

## Gate
instalador testado em VM, artefatos reais e matriz pública por feature; sem pendências impeditivas.

## Entrega
Diff pequeno, comandos executados, ambiente, build/test logs, estado de cada AC, issues e decisão de seguir ou bloquear. Atualize docs/11_STATUS.md. Não alterar PC hospedeiro.

## Revisão 2.0
Executar docs/16_SIGNING.md e 17_FINAL_AUDIT.md; AC35–AC40. Windows App Certification Kit quando aplicável, assinatura Authenticode verificada, Defender e SmartScreen preservados, teste de VM com origem internet real. Se identidade/certificado ou Store indisponível, somente build de desenvolvimento, sem distribuição pública. Nunca simular reputação ou assinatura.

## 3.1
Use AGENTS.md e MASTER_PROMPT_IGNITE.md; docs/21–33 são especificações novas, AC41–76 adicionados. Preservar código existente, marca e navegação 9 áreas, não instalar drivers de monitoramento. F19 atualização oficial candidata isolada e F20 tuning guiado; ambos devem passar gates. Revisar imagens e testes relacionados.

## Complemento 3.1
Implementar AC61–76/docs/28–33; CPU e Aplicativos separadas, parking só CPU, energia máxima CA, drivers ausentes offline, checklist e quatro temas. Usar runner de evidências Windows com fonte real.
