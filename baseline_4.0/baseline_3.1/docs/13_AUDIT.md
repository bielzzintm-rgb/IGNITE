# Auditoria inicial — resultado e limites
## Decisões revisadas
- WPF/.NET 10 mantido, mas suporte do runtime não é garantia do produto; ARM64 e LTSC condicionais.
- Telemetria: opções documentadas por edição; sem desativar auditoria ou segurança.
- Registro: nenhuma chave de escrita habilitada no catálogo inicial; nenhum pacote de tweaks de fóruns; diagnóstico de diferenças sem inferir autoria.
- Core parking/ISLC: diagnóstico e perfis de energia suportados, sem prometer que cache menor gera FPS maior.
- Hardware: somente leitura; sensores que exigirem driver incompatível ficam indisponíveis. Sem overclock/undervolt ativo.
- Edge: usar desinstalação oficial quando exposta; sem forçar remoção.
- Remoção/limpeza não é automaticamente reversível; confirmar por item.
- Distribuição: testar por build e hardware, certificar assinatura e licenças; custo de certificado pode existir.
- UX: animações e som respeitam preferências e não interferem em jogos.

## Evidência atual
Validação de coerência do kit por script local Python: IDs, referências cruzadas, modos, ausência de autorizações de escrita, estados dos AC, cobertura de módulos, arquivos e links estruturais. Resultado no relatório `validation/RESULTADO.md`. Não se trata de auditoria de segurança do código Windows nem teste em hardware. Não existe binário ou código de aplicação nesta entrega. O ambiente Linux não tem SDK .NET detectado; não foram realizados testes reais de operações, instalação, UX, hardware ou desempenho. Fontes consultadas documentalmente; não houve auditoria linha a linha de repos, nem verificação de todas as versões/licenças. Nenhuma garantia absoluta.

## Evidências que faltam
Build Windows, lockfiles/SBOM, licenças/assinaturas, análise de privilégios, testes em VM e hardware, matriz final, revisão independente, benchmarks, testes de atualização/desinstalação, validação com usuários e pesquisa de marca. O Antigravity deve registrar cada evidência; se não houver ambiente, marcar BLOCKED e desativar funcionalidade afetada.

## Revisão 2.0
Ver docs/17_FINAL_AUDIT.md e 18_DEPENDENCY_GATE.md. V1 não continha código final; v2 contém apenas referência C# pura. Auditoria documental atualizada, aprovação runtime continua bloqueada.

**Regra prevalente 2.0:** não empacotar drivers de kernel próprios ou adicionais de monitoramento; atualização de driver de dispositivo somente pelo fluxo oficial, separado e consentido de F19. Sensor indisponível permanece N/D.

## Revisão 3.1 — IGNITE
Leia docs/21_BRAND_MIGRATION.md a 33_RELEASE_CLOSURE.md. F19/F20, core parking, debloat granular e ciclo têm gates próprios AC41–AC76; 9 áreas/20 módulos. Regras de não distribuir driver de kernel próprio/de monitoramento preservadas; atualizações oficiais de driver de dispositivo exclusivamente F19, por seleção/consentimento e homologação. Tuning ativo não faz parte do primeiro release. Não aplique nenhuma mudança a host de desenvolvimento. Estado do produto NOT_RUN; revisão independente e entrega autocontida obrigatórias.

## Complemento normativo 3.1
Docs/28–33 e catalog/navigation.json prevalecem: CPU e Aplicativos próprias, mapa/controle de estacionamento apenas CPU/Estacionamento; quatro temas, drivers ausentes distintos de ofertas, checklist granular. AC01–AC76. Nenhuma alteração privilegiada no host de desenvolvimento nem PASS sem evidência.
