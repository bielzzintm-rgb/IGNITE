# Design system e interação
IGNITE / Windows Performance Engine. Desktop 1440×900 referência, mínimo alvo 1024×700 com scroll e sidebar recolhível. Janela redimensionável, teclado, leitores de tela, alto contraste, 100–200% DPI. PT-BR inicial, strings em recursos, inglês preparado. Tema escuro/claro seguindo SO e escolha explícita.

## Tokens
Usar catalog/design_tokens.json (roxo espacial). Background #0D0B16, Surface #171326, Elevated #201A31, Border #342A49, Primary #8B5CF6, Secondary #C4B5FD, Text #F5F3FF. Tema claro no mesmo catálogo. Validar WCAG AA (texto normal 4.5:1; componentes 3:1) por combinação real. Segoe UI Variable com fallback Segoe UI; 12/14/16/20/28px equivalentes DIP; números tabulares; spacing 4/8/12/16/24/32. Radius 8–12; foco visível. Não depender apenas de cor.

## Componentes
Sidebar com sete itens e Configurações no rodapé, conforme catalog/navigation.json. Busca global com deep-link local, abas de contexto e avançado recolhido. Header com breadcrumb, estado da coleta e perfil. MetricCard (value, unit, source, freshness), Chart (janela e legenda), DataGrid virtualizado (filtro, ordenação, busca, detalhes), CapabilityBadge, ActionPreview, RiskDisclosure, ConfirmationDialog, OperationProgress, Toast, RecoveryTimeline, EmptyState, ErrorState. Barra de status mostra atualização real, não progresso inventado.

## Microinterações
Troca de página fade/translate sutil 120–180ms (4–8 DIP, não mover foco); botão 80–120ms; feedback de sucesso 180ms, falha sem tremores; progresso baseado em passos reais, indeterminado quando não estimável. Animar opacity/transform, não layout pesado; não animar gráficos constantemente. Respeitar preferência de animação do Windows e toggle interno; desativar efeitos em modo gaming/bandeja/economia. Sem flashes. Feedback de som padrão desligado, opt-in, volume discreto, teste e mute; usar sons próprios licenciados ou SystemSounds; não tocar repetidamente nem em jogo, nunca único meio de notificação. Não manter áudio em background sem necessidade.

## Estados obrigatórios de toda tela
Carregando, vazia, dados válidos, desatualizados, indisponível, acesso negado, política gerenciada, conflito, erro parcial, retry, cancelamento quando suportado. N/D não é 0. Modal de confirmação descreve mudança, impacto, reversibilidade e necessidade de reinício. Feedback não bloqueia navegação; operação em andamento permanece visível.

## Acessibilidade e desempenho
AutomationProperties.Name/HelpText, ordem Tab lógica, foco restaurado após modal, atalhos sem conflitar com sistema, status legível em leitor de tela sem spam, teclado para toda ação. Testar zoom, contrastes, idioma expandido e sem movimento. Virtualizar tabelas, evitar polling UI quando invisível. Referências em assets/ ilustram layout e dados fictícios.

## Teste de usabilidade
Encontrar análise, limpeza, gaming, relatório e reversão em até três interações a partir da visão geral (meta). Testar com pelo menos 5 participantes voluntários, tarefas sem orientação, registrar taxa de conclusão, erros e tempo. Nenhuma animação em captura/benchmark; nenhum som durante jogos.


## Identidade 3.1
IGNITE sem slogan; símbolo orbital e foguete em violeta. Header com estrelas estáticas raras, sem texturas sob tabelas, sem partículas contínuas. Dashboard prioriza quatro métricas, CPU, processos observados, status de drivers e atalhos. O mapa de processadores lógicos fica exclusivamente em CPU/Estacionamento. Debloat e Drivers visíveis como áreas. Botão único inicia ciclo, não autoriza mutação automática. Loader da órbita tem modo reduzido, progresso baseado em unidade real, não percentuais temporizados. O design conceitual `brand/02_concept_dashboard.png` é inspiracional; as referências exatas de telas são `assets/` e o manifesto.

## Complemento normativo 3.1
Docs/28–33 e catalog/navigation.json prevalecem: CPU e Aplicativos próprias, mapa/controle de estacionamento apenas CPU/Estacionamento; quatro temas, drivers ausentes distintos de ofertas, checklist granular. AC01–AC76. Nenhuma alteração privilegiada no host de desenvolvimento nem PASS sem evidência.
