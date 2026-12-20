# IGNITE 6.0 — Auditoria estática dos anexos de debloat (19/12/2026)

## Escopo e resultado

Analisados localmente e somente como dados os arquivos anexados `Windows10DebloaterGUI.ps1` e `Pack Lite Xerife Tech.exe`. Não executados, não instalados, nenhuma modificação de sistema, nenhum download de payload nem cópia do código para o produto. Os arquivos são evidência, **não dependências**. SHA-256 serve para identificar exatamente a amostra auditada, não atesta segurança, licença ou autoria.

| Anexo | Tamanho | SHA-256 | Resultado |
|---|---:|---|---|
| Windows10DebloaterGUI.ps1 | 76.621 bytes | 80ebb7f0d1992a20f8710d4a75b3756615a3729c11b3eb136e5b39aacccbcdbe | Conteúdo textual legível, 1.487 linhas; auditoria estática concluída; execução e homologação não executadas |
| Pack Lite Xerife Tech.exe | 5.898.794 bytes | 1824761581076a7196ec120f411348235d84ba38c6ca22f0ebd6cea3413ac035 | Identificação do empacotador e inventário concluídos; conteúdo dos scripts indisponível por criptografia |

A documentação `auditoria/anexos_60_inventory.json` registra metadados dos 15 arquivos internos, listas reais de AppX do PS1 e conflitos. `auditoria/anexos_60_acoes.csv` fornece rastreabilidade de operações por faixa de linha, risco e decisão. **Listas originais no inventário são evidência de auditoria, NÃO presets nem instruções executáveis.**

## 1. Windows10DebloaterGUI.ps1: estrutura

O título, o tamanho, as 1.487 linhas e os trechos observados são consistentes com [Windows10DebloaterGUI.ps1 do repositório Sycnex](https://github.com/Sycnex/Windows10Debloater/blob/master/Windows10DebloaterGUI.ps1), arquivado pelo mantenedor em 21/09/2023 (consulta web). Não foi comprovada identidade byte a byte da amostra com um commit oficial; upstream é MIT, mas conferir licença e origem exatas antes de qualquer reutilização. Não copiar a interface WinForms do original. O projeto é antigo, focado no Windows 10, e não é uma dependência mantida/validada para todas as builds de Windows 11.

A amostra tem 50 itens declarados na lista de remoção de AppX, 26 declarados na lista de preservação (inclui expressões e curingas), e 7 nomes exatos em ambas. A lista de pacotes não removíveis é detectada dinamicamente, com fallback antigo. Esses números **não são serviços** nem provam que qualquer item esteja presente, seguro ou removível no PC do usuário.

### Fluxo observado e proposta IGNITE

| Evidência (linhas no PS1 original) | O que o código faz | Decisão |
|---|---|---|
| 120–183, 497–664 | Inventaria AppX do usuário/todos e provisionados, constrói checklist de seleção com indicação de não removível e conflitos. | **Aproveitar conceito**, separar apps e serviços na interface, inventariar realmente, permitir checkbox em elegíveis e explicar indisponibilidade. |
| 186–205, 530–555 | Lê/salva e executa `custom-lists.ps1` e compõe padrões de regex. | **Reimplementar** preferências como dados tipados não executáveis, IDs exatos, sem dot-sourcing nem regex genérica na execução. |
| 667–681 | Remove AppX de acordo com blocklist, incluindo provisionados e tentativa no inventário AllUsers. | **Condicional**: seleção por pacote e usuário explicitamente confirmados; remover provisionamento é operação separada e afeta novos usuários. Não ampliar escopo silenciosamente. |
| 682–727, 950–965 | Remove todos AppX fora da whitelist, modifica Store Installer e WAP Push, depois ajustes amplos de privacidade, chaves e menu. | **Não importar** o botão remove-all e não alterar serviços de Store, MDM/gerenciamento ou dependências; preservação por segurança é mais abrangente que whitelist. |
| 732–773, 1327–1369 | Exclui chaves de contratos de apps (background, launch, protocolo, arquivos, shared targets; inclui Xbox). | **Bloquear**: possível corrupção de registro do pacote, associações e funcionalidades. |
| 775–879, 1183–1326 | Preferências de anúncios, Cortana/Pesquisa, sugestões, feedback, localização e antigas políticas de Wi-Fi; política de telemetria; tarefas Xbox/experiência/diagnóstico e serviços. | **Separar** categorias; só controles documentados da versão e por consentimento, sem desligar segurança/diagnóstico indiscriminadamente nem serviços gerenciados. Nunca preset automático de telemetria agressivo. |
| 881–965, 1370–1380 | Reescreve layout Start, reinicia Explorer, limpa CloudStore, desafixa tiles. | **Não importar** como performance: altera interface pessoal e interrompe shell. |
| 968–1073 | Tenta reverter via re-registro de pacotes, valores fixos, habilitação de tarefas e serviços. | **Não é rollback exato**. IGNITE guarda estado real por item, verifica antes/depois, não sobrescreve mudança externa. |
| 1095–1182 | Mexe em associações PDF do sistema. | **Bloquear** alterações forçadas; respeitar escolha de app padrão por mecanismos oficiais. |
| 1382–1460 | Move arquivos do OneDrive, desinstala, mata Explorer e apaga pastas. | **Bloquear** manipulação de dados do usuário. Desinstalação autorizada do OneDrive é separada, sem apagar/mover arquivos pessoais e com aviso à sincronização. |
| 1462–1485 | Instala .NET 3.5 com DISM e cambia o tema do Windows. | Instalação opcional somente em Manutenção após confirmação, nunca debloat; temas da UI IGNITE não alteram preferências do Windows. |

### Principais riscos técnicos observados

- Autoelevação em UAC e uso de ExecutionPolicy Bypass (linhas 16–32); execução em admin do script todo e dot-sourcing de arquivo de configuração local, desnecessários em uma aplicação com broker privilegiado mínimo.
- `SilentlyContinue` repetido e mensagens de sucesso sem verificação pós-operação; não é prova de efetividade. Funcionalidade FixWhitelistedApps é chamada na linha 957, mas nenhuma definição aparece na amostra.
- Regex unido sem escapar tokens, uso de wildcard e possibilidade de colisões com nomes; listas contêm StorePurchaseApp e componentes Xbox simultaneamente como preservados e removíveis. `Remove All` por complemento seleciona desconhecidos, e o checkbox do original tende a marcar apps novos; IGNITE deve fazer o oposto. Não existe evidência estática de ampla lista de serviços elegíveis no PS1.
- A amostra muda explicitamente três serviços via Start/Stop/Set-Service: InstallService, dmwappushservice, DiagTrack. Não usar nenhum deles como candidato automático. As tarefas desativadas incluem salvar jogos Xbox e diagnósticos; reversão pode alterar estado original e políticas. Parte de desinstalar KBs é apenas comentário, não execução observada.
- Ponto de restauração sem confirmação de sucesso e reinstalação genérica por manifesto não garantem recuperação de pacote; arquivos e licenças necessários para restaurar apps podem não estar disponíveis. Não oferecer promessa de reversão total.
- UI fixa (500x570), lógica em eventos de clique e esperas síncronas; não copiar layout nem arquitetura. IGNITE deve manter WPF responsivo, progresso real, tarefas fora do UI thread.

## 2. Pack Lite Xerife Tech.exe

O arquivo é uma imagem PE32 x86 com ZIP anexado. Cabeçalho indica data de link 10/02/2015 (não comprova data da criação do pack). `strings` indica AutoPlay Media Studio Runtime e ZipArchive. Diretório de certificados PE está vazio (RVA e tamanho 0); isso não é prova de malware, mas não há assinatura Authenticode embutida nesse cabeçalho.

A tabela central ZIP é legível e declara 15 entradas (8.945.540 bytes descomprimidos ao todo), todas com flag de criptografia = 1. Inventário completo no JSON:

- Interface: `AutoPlay/autorun.cdd`, dois botões, áudio, ícones e imagem.
- Runtime: `autorun.exe`, `lua5.1.dll`, `lua51.dll`.
- Candidatos a lógica de manutenção: `AutoPlay/Docs/win.bat` (6.703 bytes), `Win10.ps1` (1.985), `Win10.psm1` (245.274), `CompactOS.cmd` (56).

Tentativa de leitura de cada um dos quatro arquivos de texto via biblioteca ZIP, sem execução/extratação, retornou erro de senha obrigatória. Não foi feita tentativa de quebrar senha, extrair binários ou abrir/rodar o SFX. Nomes dos arquivos sugerem automação, mas **não revelam comandos, serviços desativados, critérios, reversão ou ganhos**. Nenhum deles está homologado. Sem análise do payload, classificação de malware, ausência de riscos ou lista de ações não podem ser comprovadas. A origem/licença de bibliotecas, scripts e assets internos também é desconhecida.

**Próximo passo:** usuário/fornecedor pode fornecer o `win.bat`, `Win10.ps1`, `Win10.psm1`, `CompactOS.cmd` em formato texto ou a senha autorizada do ZIP para auditoria exclusivamente estática em workspace isolado e com limites. O executor do Antigravity NÃO deve contornar essa condição, executar o pack ou copiar suas DLLs/EXEs; marque o item BLOCKED_PASSWORD_REQUIRED até haver fonte legível, licença e avaliação. Não empacotar anexos executáveis no instalador nem no kit. A funcionalidade independente de debloat pode avançar com fontes oficiais; a análise exata do pack continua pendente e não deve ser declarada pronta.

## 3. Integração nativa — design seguro e extensível

Reaproveitar o conceito de catálogo e seleção do PS1, não seus comandos nem os dados como um preset.
- Categorias na área Debloat: **Serviços** (inventário de serviços nativos detectados; busca/filtros), **Aplicativos** (AppX instalados e provisionados separados), **Privacidade** (preferências documentadas), **Tarefas opcionais** (por caminho completo e escopo), **Inicialização** (itens de usuário), **Recursos opcionais** (manutenção documentada, não remoção clandestina).
- Serviço: estado atual, recomendação, descrição simples, dependentes, impacto, ação desejada `manter / iniciar sob demanda / desativar` conforme elegibilidade. Caixa marcada = alterar item na proposta, nunca executar imediatamente; itens já no alvo ou não elegíveis têm estado claro. A pré-seleção só inclui candidatos aprovados, compatíveis e selecionáveis. Permitir selecionar/deselecionar tudo **visível e elegível**, nunca incluir protegidos. Não é erro ter zero candidato aplicável, quando os serviços analisados estão já seguros. Lista deve mostrar todos os serviços detectados, embora somente os elegíveis tenham ação habilitada.
- App: usar identidade completa do pacote, dependências/frameworks, NonRemovable, Store/Xbox/Gaming Services, componentes de segurança e identidades do usuário; selecionar somente consentido. Manter dados de configuração sem execução de script; alterações de provisionamento e todos os usuários exigem operação distinta, autorização e garantia de escopo.
- As categorias são opções separadas, não uma promessa de FPS. P0: preflight por build/edição, fingerprint, origem, GPO/MDM, estado de rede/serviços/periféricos e dependências reais. Aplicar por transação via broker, journal durável, backup por item, readback, restauração condicional sem sobrescrever alteração externa, explicação de bloqueio em linguagem simples. Não oferecer remoção/apagamento de serviços do SCM; apenas mudanças suportadas e reversíveis.
- Benchmarks pareados autorizados (antes/depois, CPU ociosa/RAM/processos, FPS e frametime/1% low, funcionalidade do Windows e jogo/live), jamais contar redução arbitrária de processos como prova de benefício.
- Referências candidatas (não autorizar execução de download): [Windows10Debloater Sycnex, arquivado](https://github.com/Sycnex/Windows10Debloater), [Win11Debloat Raphire](https://github.com/Raphire/Win11Debloat), [WinUtil](https://github.com/ChrisTitusTech/winutil), [Microsoft Service Configuration](https://learn.microsoft.com/en-us/windows/win32/Services/service-configuration), [Microsoft AppX Package cmdlets](https://learn.microsoft.com/powershell/module/appx/). Revalidação de licença, versão, suporte e matriz Windows real obrigatória antes de cada ação.

## 4. Critérios de auditoria a vincular ao gate 6.0

1. Inventário de serviços detectados completo com pesquisa, estados diferentes de seleção, elegíveis, já ajustados e bloqueados. UI checkbox selecionável ao mouse/teclado, seleção preservada em filtro/resize, aplicar somente proposta congelada e confirmada; revalidar candidatos.
2. Lista AppX com identidade exata, sem regex, sem unknown auto-select; preservação de Microsoft Store, gaming/anticheat, segurança, dependências. Testar divergência entre listas originais, pacotes removíveis/protegidos e scopes.
3. Política de entrada de dados: proibido executar PS1/BAT/CMD/EXE de terceiros e custom-lists.ps1; somente propriedades/IDs tipados em catálogo, com licença e homologação. Pack permanece BLOCKED até fonte autorizada.
4. Simular falha parcial, UAC negada, serviço já no alvo, dependência viva, GPO/MDM, divergência externa e reboot; nunca reportar concluído sem verificação. Testar preservação de preferências, arquivos pessoais, Store, Windows Update, Defender, VPN, rede, áudio/periféricos, periféricos de jogo/live.
5. Auditoria antes do release: verificar que nenhuma referência de inventário de terceiros entrou como código executável/preset automático; que a lista tem uma origem diferente para app e serviço; que todos os riscos, pendências e resultados foram reportados.

**Conclusão:** há muito reaproveitamento conceitual legítimo no PS1 (seleção/inventário por categoria), mas a lógica Windows 10 legada tem comportamentos incompatíveis com o contrato seguro e reversível do IGNITE. O pack não é auditável no conteúdo sem senha/texto fonte. Nenhum executável/anexo está homologado; o desenho 6.0 não substitui testes e compilação Windows.
