# Curadoria de dependências e ferramentas
Nenhum binário externo incluído. Versões exatas, licença transitiva, assinatura e CVEs precisam ser avaliadas no commit real; links são referências, não aprovação.
| Dependência | Decisão |
|---|---|
| .NET 10/WPF, Windows SDK | Base; fixar SDK suportado e RIDs, analyzers, runtime atualizado |
| CommunityToolkit.Mvvm, Microsoft.Extensions | Candidatas para UI/DI/log; evitar duplicar frameworks |
| CsWin32 | Candidata a bindings tipados; limitar APIs e validar structs/handles |
| System.Management / ServiceProcess | Candidatas; lidar com permissões, timeout, indisponível |
| PresentMon | Candidato para captura ETW sem overlay; versão/schema, licença, redistribuição, anti-cheat e overhead |
| TraceEvent / WPR/WPA | Candidatos para investigação explícita; não coletar continuamente |
| LibreHardwareMonitor | Não incluir no release inicial; documentação MPL-2.0 e acesso por PawnIO; legado WinRing0 reportado como vulnerável. Nenhum driver extra. Revisão futura isolada não autoriza distribuição |
| NVML / AMD ADLX / DXGI | Leitura opcional; validar SDK, redistribuição, driver e versão, sem pacote de driver adicional |
| Microsoft.Data.Sqlite | Candidata; avaliar dependência nativa, retenção, migrations, corrupção |
| Serilog | Opcional; preferir um único pipeline de log |
| LiveCharts2 | Opcional; medir overhead e licenças; gráficos WPF simples como fallback |
| xUnit / FlaUI | Candidatos de testes; FlaUI somente no runner/VM |
| Inno Setup / Windows SDK SignTool / WACK | Distribuição/teste; WACK só quando aplicável |
| NuGet Audit, .NET analyzers, CodeQL, CycloneDX | Ferramentas candidatas, confirmar licença/ambiente; nenhuma varredura real sem lockfile |
| WinUtil, Sophia, Win11Debloat | Referência documental, nunca executar scripts externos ou copiar sem licença e análise |
| Quick CPU/ISLC | Referência funcional, sem redistribuição; identificar conflitos |
## Gate por pacote
Nome, origem oficial, versão/tag/commit, hash, SPDX e notices, transitivas, native assets por RID, CVE/avisos, capacidade de elevação, assinatura, testes Windows/anti-cheat, fallback, responsável e justificativa. Lockfiles revisados e restore bloqueado. Dependência não aprovada não entra no pacote público. Separar teste de produção. Sem APIs pagas obrigatórias no runtime; assinatura/publicação pode ter custos.
## Agentes
Arquitetura, Windows/API, segurança, UX, benchmark, release e revisor independente; escopos de arquivo distintos. Aplicar skill local ignite-audit; verificar instalação real de ferramentas antes de afirmar uso. Nenhum agente executa mutações no host.

## Revisão 3.1 — IGNITE
Leia docs/21_BRAND_MIGRATION.md a 33_RELEASE_CLOSURE.md. F19/F20, core parking, debloat granular e ciclo têm gates próprios AC41–AC76; 9 áreas/20 módulos. Regras de não distribuir driver de kernel próprio/de monitoramento preservadas; atualizações oficiais de driver de dispositivo exclusivamente F19, por seleção/consentimento e homologação. Tuning ativo não faz parte do primeiro release. Não aplique nenhuma mudança a host de desenvolvimento. Estado do produto NOT_RUN; revisão independente e entrega autocontida obrigatórias.

## Complemento normativo 3.1
Docs/28–33 e catalog/navigation.json prevalecem: CPU e Aplicativos próprias, mapa/controle de estacionamento apenas CPU/Estacionamento; quatro temas, drivers ausentes distintos de ofertas, checklist granular. AC01–AC76. Nenhuma alteração privilegiada no host de desenvolvimento nem PASS sem evidência.
