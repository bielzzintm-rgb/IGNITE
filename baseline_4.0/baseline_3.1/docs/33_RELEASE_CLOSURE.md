# Resolver cinco pendências no repositório real
## Pré-requisito
Obter fonte Antigravity: solution, csproj, arquivos, tests, lockfiles, manifesto, commit; sem credenciais. NEXCORE.exe não substitui fonte. Identificar runner Windows ou VM isolada, SDK .NET 10 fixado, Git, Windows SDK e Inno Setup, SignTool. Compilar referências antes de integrar. Ausente fonte/ambiente: BLOCKED.
| Pendência | Procedimento | Evidência | AC |
|---|---|---|---|
| C# | restore lockfile, build Release com analyzers, dotnet test, publish self-contained win-x64, smoke UI | commit/SDK/RID, logs, TRX, hash EXE/Setup e assinatura | 72 |
| Windows | VM snapshot limpa, conta padrão/UAC, upgrade/uninstall/crash-recovery, teclado/DPI e GPO | build/edição, roteiro, logs, capturas | 73 |
| Hardware | Intel/AMD/NVIDIA/Intel GPU, OEM, desktop/notebook CA/DC; fixtures missing/offer e dispositivo não crítico isolado autorizado; nunca fabricar defeito | modelos anonimizados, PnP antes/depois, driver/OS, temp/energia/rollback | 74 |
| Benchmark | PresentMon sem injeção; configurações iguais, jogo com/sem live A/B/C/D ≥5 pares, FPS/1% low/P99 e qualidade live/overhead | raw CSV, collector, configuração, hardware, pares e relatório | 75 |
| Auditoria | revisor distinto, diff, broker/ACL, supply-chain, driver/debloat/Edge/energia/temas, testes negativos, corrigir/retestar | findings arquivo/linha/severidade, fix commit, retest, SBOM, assinatura e decisão | 76 |
Somente Windows e hardware de teste autorizados. Não instalar drivers, alterar energia ou desinstalar apps no PC de desenvolvimento. Hardware não homologado modo leitura; bloqueios não viram PASS.
## Runner
scripts/Invoke-ReleaseEvidence.ps1 coleta logs de desenvolvimento, compila referências e solução indicada/testa, o wrapper não solicita alterações de sistema nem publica, mas MSBuild e testes executam código do repo: revisar antes, usar runner isolado e filtro real read-only. Invocação: .\scripts\Invoke-ReleaseEvidence.ps1 -Solution caminho.sln -EvidenceDirectory .\evidence -ReadOnlyTestFilter "TestCategory=ReadOnly" -ReviewedSourceAndIsolatedRunner (exemplo de filtro; mapear ao framework real e verificar que não é zero testes). Analisar logs, TRX e cobertura; completar testes reais, dependências, assinatura, auditoria manual. Não gera PASS automático. 
