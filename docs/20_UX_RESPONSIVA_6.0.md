# IGNITE 6.0 — interface simples, responsiva e acessível
Print Debloat: header longo e botões ocupam área, título cortado; descrições espremidas; caixa indisponível sem explicação. Usuário relata sobreposição ao reduzir janela; sem código/foto do resize não afirmar causa precisa. Manter identidade, 4 temas e 11 áreas, evitar novas guias.
## Layout WPF
Usar Grid/DockPanel/WrapPanel, Auto/*, MinWidth pertinentes, TextWrapping e altura adaptativa, sem Canvas/fixed coordinates/fixed window size. DPI-aware PerMonitorV2 quando suportado, DIP, estilos acessíveis. Breakpoints por ActualWidth área útil:
- 1200 DIP+: sidebar labels 220, métricas e ações em grid.
- 960–1199: sidebar compacta 64 e tooltip; breadcrumbs curtos; cards 2-col.
- 800–959: sidebar drawer/compacta; header duas linhas, toolbar wrap, cards 1/2 conforme espaço; tabelas viram cards expansíveis.
- Abaixo do alvo 800x600 DIP, adaptar quanto possível e fallback scroll controlado em área física pequena/DPI alto. Minimizar e retomar mesmo estado.
Área principal scroll vertical; DataGrid virtualizado com altura disponível e scroll próprio, evitar ScrollViewer externo infinito. Footer CTA fora do scroll, não overlay sobre checkbox; popups dentro work area. Truncate só detalhe redundante com tooltip/acessibilidade, CTA e rótulo críticos sempre acessíveis. 
## Linguagem natural
| Antes | Depois |
|---|---|
| Snapshot | Cópia das suas configurações |
| SHA-256 | Verificação da integridade |
| CAS | Restaurar minhas alterações sem apagar outras mudanças |
| R0 | Só consulta |
| R1 | Alteração reversível |
| R2 | Atenção: mudança importante |
| CP02 / GUID / PERFBOOSTMODE | Nome do perfil / identificação nos detalhes / Modo turbo |
| CA / DC | Na tomada / Na bateria |
| Readback | Confirmando alterações |
| NOT_RUN / BLOCKED | Ainda não testado / Não disponível: motivo |
| N/D | Não foi possível medir |
| Reboot pending | Precisa reiniciar |
Manter IDs/hash/risk técnico em logs e detalhes avançados, não confundir reversível com garantia, não ocultar risco. Descrição efeito, o que não faz, requisito e desfazer. Status texto+ícone não só cor, Lucide local, teclado e UI Automation, leitor de tela.
## Feedback, testes
Incorporar revisão 5.5 (baseline_5.5_delta/PROMPT_5.5_REVISADO.md): único orquestrador, async I/O, p95 feedback inicial <=100ms alvo, percent real/indeterminado se desconhecido, sem bloquear UI, cancelamento seguro. Não duplicar estado. Loader não cobre ações/checkbox sem motivo. Resultados separados processado, verificado, ignorado, bloqueado.
Mockups assets_60 são ilustrações, anteriores preservados. Testar Windows 1920x1080, 1366x768, 1024x768 e 800x600 DIP quando área permite, resoluções físicas pequenas, DPI 100/125/150/200%, maximizar/restaurar, minimizar/retomar, monitores mistos, 4 temas. Screenshots e UI Automation asserts de bounding rectangle, acessibilidade, tab order, scroll e hit-test. 1000+ linhas e seleção após scroll. AC225–229.
