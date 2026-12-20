# Especificação funcional
## Objetivo
Otimizar recursos comprovadamente dispensáveis e diagnosticar gargalos, sem modificar segurança ou sacrificar estabilidade. Público: usuários domésticos, gamers e notebooks. Local-first, sem conta obrigatória, português brasileiro inicial e recursos localizáveis. Nome de trabalho IGNITE, aprovado como direção visual; verificação de marca pendente.

## Módulos internos (não são guias principais)
| ID | Guia | Funções e limites |
|---|---|---|
| F01 | Visão geral | Inventário, métricas, alertas, análise, plano prévio; sem ação ao simplesmente abrir. |
| F02 | CPU e energia | Topologia, clocks reportados, temperatura disponível, planos existentes, exportação, troca temporária de plano suportado; mapa lógico, leitura real de estacionamento, perfil de núcleo mínimo e energia mediante homologação, revisão e confirmação. |
| F03 | GPU e hardware | Adaptadores, VRAM, sensores, driver, energia/ventoinha apenas se suportado; tuning somente leitura. |
| F04 | Memória | Total, disponível, commit, working set, cache/standby quando fonte suportar, hard faults; recomendar fechar apps escolhidos, não esvaziar cache automaticamente. |
| F05 | Processos | CPU por intervalo, RAM, disco quando disponível, identidade PID+hora, encerramento gracioso de app do próprio usuário com confirmação. |
| F06 | Inicialização | Inventário por origem, impacto medido, gerenciar itens de terceiros suportados; nenhuma alteração de item de segurança. |
| F07 | Debloat | Lista de apps opcionais, recursos de interface, candidatos condicionais; plano granular, nunca lote cego. |
| F08 | Serviços | Estado, tipo, dependências, consumo atribuível quando possível, inspeção; serviços de terceiros opcionais apenas após prova de independência e consentimento. |
| F09 | Privacidade | Diagnóstico e navegação para controles oficiais; preferências opcionais somente se respeitar política/edição. |
| F10 | Registro | Inventário restrito, comparação, origem, tipo, diferenças e documentação; edição só de preferências documentadas e homologadas, não editor arbitrário. |
| F11 | Armazenamento | Prévia de temporários elegíveis, lixeira via UI oficial, arquivos grandes/duplicados somente relatório, espaço e saúde quando suportado. |
| F12 | Aplicativos | Win32/MSI/AppX/MSIX/WinGet, escopo usuário/máquina, desinstalação oficial interativa; Edge apenas se suportado; preservar WebView2. |
| F13 | Gaming | Perfis locais, detecção de jogo pelo processo, mudança temporária de plano aprovada, restauração compare-and-swap, conflito com Quick CPU/ISLC. |
| F14 | Latência e rede | ETW DPC/ISR em captura explícita, diagnóstico ping/jitter/perda com destino aprovado; não prometer ping menor. |
| F15 | Benchmark | FPS, frametime, percentis, amostras comparáveis, CSV e relatório, nenhuma pontuação inventada. |
| F16 | Diagnóstico | Eventos operacionais selecionados, drivers, falhas, integridade via interfaces oficiais; sem upload automático nem reparo destrutivo. |
| F17 | Recuperação | Journal, snapshots de configurações, reversão segura, pendências, relatório de operações irreversíveis. |
| F18 | Configurações | Idioma, tema, animações, som opt-in, amostragem, retenção, privacidade, exportação, acessibilidade. |
| F19 | Drivers | Inventário por instância, driver presente, ofertas Windows Update, comparação contextual, exportação disponível, encaminhamento oficial e atualização selecionada somente após homologação. |
| F20 | Central de tuning | Compatibilidade CPU/GPU, clocks/temperaturas disponíveis, ferramenta oficial e histórico de estabilidade; nenhuma escrita de clocks/voltagens/fans no release inicial. |

## Automação
Abrir aplicativo = monitorar/diagnosticar, nunca alterar o PC por padrão. Botão Otimizar agora inicia análise e ciclo guiado; aplicação exige prévia e confirmação ou regra R1 explicitamente pré-autorizada, nunca mutação no startup. Ações especializadas podem ser executadas separadamente. Modo gaming só aplica ações reversíveis previamente homologadas e autorizadas para perfil específico. Limpeza automática apenas de arquivos temporários próprios do IGNITE com retenção e limites; limpeza de temporários de terceiros exige revisão. Sem rotina que mata processos ou limpa memória por porcentagem. Quando encerrar jogo, tentar restaurar apenas se o valor atual ainda for o aplicado e a propriedade do ajuste estiver comprovada. Se outro otimizador está ativo, suspender escrita conflitante.

## Não objetivos
Overclock/undervolt ativo, controle de fans, firmware, driver próprio, limpeza genérica do registro, atualizações automáticas ou em lote de drivers, firmware/BIOS e catálogos de terceiros, remoção de componentes protegidos, desativação de segurança, otimizador de ping por hacks, garantia de FPS. Não substituir ferramentas especializadas quando o suporte não existe.


## Navegação oficial 3.1
| Área | IDs |
|---|---|
| Início | F01 |
| CPU | F02, F20 |
| Desempenho | F03, F04, F05 |
| Gaming | F13, F14, F15 |
| Debloat | F06, F07, F08, F11 |
| Aplicativos | F12 |
| Drivers | F19 |
| Sistema | F09, F10, F16 |
| Recuperação | F17 |
| Configurações | F18 |

CPU: Visão geral, Estacionamento (único mapa/controle), Energia e Overclock e tuning. Início não mostra estacionamento nem controles de energia. F19 tem Ausentes, Atualizações, Problemas e Histórico. F12 vira guia Aplicativos. F07 checklist e todos elegíveis. F18 quatro temas. Docs/28–33.

## Complemento normativo 3.1
Docs/28–33 e catalog/navigation.json prevalecem: CPU e Aplicativos próprias, mapa/controle de estacionamento apenas CPU/Estacionamento; quatro temas, drivers ausentes distintos de ofertas, checklist granular. AC01–AC76. Nenhuma alteração privilegiada no host de desenvolvimento nem PASS sem evidência.
