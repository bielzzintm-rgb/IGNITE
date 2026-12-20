# Auditoria final — procedimento e estado
## Estado
Nenhum código final de aplicativo existia no kit v1. Revisão v2 inclui apenas referência matemática C# sem dependências externas e validador Python. Não é possível aprovar o código final inexistente. Linux sem dotnet/csc detectado; build WPF, assinatura, WACK, benchmarks e integração Windows BLOCKED/NOT_RUN. Nenhuma alteração de PC.
## Findings e gates
- A01 alto: driver legado WinRing0 pode causar detecção e vulnerabilidade. Resolução na especificação: nenhum driver adicional, inclusive PawnIO; conferir pacote real e dependências nativas. Runtime pendente.
- A02 alto: publicação sem identidade/reputação não é homologação. Bloquear release até assinatura válida e VM limpa. Pendente.
- A03 alto: broker elevado e IPC: revisar ACL, autenticação, PID/identidade, allowlist, validação de argumentos, path traversal/reparse, TOCTOU, permissões e journal. Testes adversariais em VM. Pendente.
- A04 alto: automação de serviço/registro pode afetar proteção e apps. Catálogo deny by default; dependências e compatibilidade, sem shell arbitrário, reversão compare-and-swap. Pendente runtime.
- A05 médio: duplicação Quick CPU/ISLC e alterações externas. Lock/ownership e detecção; simular crash e conflito. Pendente.
- A06 médio: métricas inconsistentes, confundir FPS, 1% low, p99, frame generation. Contrato de dados versionado; referência matemática e testes de fixtures. C# não compilado.
- A07 médio: custo do próprio app. Captura ETW com limite, amostragem adaptativa, sem som/animação durante benchmark. Pendente.
- A08 médio: excesso de guias no desenho anterior. Navegação 9 áreas e rodapé, busca e estados N/D. Validação estrutural; usabilidade pendente.
- A09 alto: dependência externa sem versão/licença/SBOM. Gate docs/18; sem aprovação de versão agora.
- A10 alto: distribuição pública, dados e atualizações. Revisar privacidade, retenção, assinatura de updates, política de segurança, vulnerabilidades, instalador e recuperação. Pendente.
## Passes independentes exigidos
Arquiteto revisa fronteiras e ameaça; especialista Windows revisa API/compatibilidade; agente segurança revisa código privilegiado, logs e dependências; QA reproduz testes; performance testa benchmark; release verifica artefato e assinatura. Agentes não aprovam o próprio trabalho. Registrar commit, arquivos/linhas, severidade, evidência, correção e reteste. Review de código não substitui teste de integração; SAST não certifica ausência de falhas. Nenhuma issue crítica/alta aberta no escopo publicado; risco médio residual documentado.
## Comandos de CI (executar no projeto real Windows)
`dotnet --info`; `dotnet restore <solution> --locked-mode` (após gerar/revisar lockfiles); `dotnet build <solution> -c Release --no-restore -warnaserror`; `dotnet test <solution> -c Release --no-build --logger trx`; `dotnet package list <solution> --include-transitive --vulnerable --format json` (sintaxe confirmar com help da SDK fixada). Verificar saída e JSON, não apenas exit code. Rodar analyzers .NET, lint, scanner de segredos, SBOM e ferramenta de análise estática candidata CodeQL ou equivalente, conforme licença e disponibilidade. Testar adapters/IPC/recuperação em VM. Não marcar PASS se relatório ausente. Registrar evidência por AC e assinar somente artefato aprovado.

## Revisão 3.1 — IGNITE
Leia docs/21_BRAND_MIGRATION.md a 33_RELEASE_CLOSURE.md. F19/F20, core parking, debloat granular e ciclo têm gates próprios AC41–AC76; 9 áreas/20 módulos. Regras de não distribuir driver de kernel próprio/de monitoramento preservadas; atualizações oficiais de driver de dispositivo exclusivamente F19, por seleção/consentimento e homologação. Tuning ativo não faz parte do primeiro release. Não aplique nenhuma mudança a host de desenvolvimento. Estado do produto NOT_RUN; revisão independente e entrega autocontida obrigatórias.

## Complemento normativo 3.1
Docs/28–33 e catalog/navigation.json prevalecem: CPU e Aplicativos próprias, mapa/controle de estacionamento apenas CPU/Estacionamento; quatro temas, drivers ausentes distintos de ofertas, checklist granular. AC01–AC76. Nenhuma alteração privilegiada no host de desenvolvimento nem PASS sem evidência.
