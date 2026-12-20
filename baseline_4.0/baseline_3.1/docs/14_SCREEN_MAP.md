# IGNITE — mapa visual 3.1

9 guias primárias + Configurações no rodapé; 20 módulos internos, 37 telas individuais e atlas. Referência normativa de estrutura: assets/ e manifesto. Dados ilustrativos, nunca fallback de produção.

| ID | Área | Tela | Referência |
|---|---|---|---|
| F01 | Início | Visão geral | [01_dashboard.png](../assets/01_dashboard.png) |
| F02 | CPU | Visão geral CPU | [f02_cpu.png](../assets/f02_cpu.png) |
| F03 | Desempenho | GPU e hardware | [f03_gpu.png](../assets/f03_gpu.png) |
| F04 | Desempenho | Memória | [f04_memoria.png](../assets/f04_memoria.png) |
| F05 | Desempenho | Processos | [f05_processos.png](../assets/f05_processos.png) |
| F13 | Gaming | Perfis | [f13_perfis.png](../assets/f13_perfis.png) |
| F14 | Gaming | Latência e rede | [f14_latencia.png](../assets/f14_latencia.png) |
| F15 | Gaming | Benchmark | [f15_benchmark.png](../assets/f15_benchmark.png) |
| WB01 | Gaming | Carga simultânea | [02_workload.png](../assets/02_workload.png) |
| F06 | Debloat | Inicialização | [f06_inicializacao.png](../assets/f06_inicializacao.png) |
| F07 | Debloat | Debloat | [f07_debloat.png](../assets/f07_debloat.png) |
| F08 | Debloat | Serviços | [f08_servicos.png](../assets/f08_servicos.png) |
| F11 | Debloat | Armazenamento | [f11_armazenamento.png](../assets/f11_armazenamento.png) |
| F12 | Aplicativos | Aplicativos | [f12_aplicativos.png](../assets/f12_aplicativos.png) |
| F09 | Sistema | Privacidade | [f09_privacidade.png](../assets/f09_privacidade.png) |
| F10 | Sistema | Registro | [f10_registro.png](../assets/f10_registro.png) |
| F16 | Sistema | Diagnóstico | [f16_diagnostico.png](../assets/f16_diagnostico.png) |
| F17 | Recuperação | Recuperação | [f17_recuperacao.png](../assets/f17_recuperacao.png) |
| F18 | Configurações | Configurações | [f18_configuracoes.png](../assets/f18_configuracoes.png) |
| F19 | Drivers | Central de drivers | [f19_drivers.png](../assets/f19_drivers.png) |
| F20 | CPU | Overclock e tuning | [f20_tuning.png](../assets/f20_tuning.png) |
| DB01 | Debloat | Recursos e tarefas | [db01_recursos_tarefas.png](../assets/db01_recursos_tarefas.png) |
| DR01 | Drivers | Revisão de atualização | [dr01_revisao.png](../assets/dr01_revisao.png) |
| OP01 | Início | Otimização • prévia | [op01_previa.png](../assets/op01_previa.png) |
| OP02 | Início | Otimização • execução | [op02_execucao.png](../assets/op02_execucao.png) |
| OP03 | Início | Otimização • resultado | [op03_resultado.png](../assets/op03_resultado.png) |
| CP01 | CPU | Estacionamento | [cp01_estacionamento.png](../assets/cp01_estacionamento.png) |
| CP02 | CPU | Energia | [cp02_energia.png](../assets/cp02_energia.png) |
| DR02 | Drivers | Ausentes | [dr02_ausentes.png](../assets/dr02_ausentes.png) |
| DR03 | Drivers | Atualizações | [dr03_atualizacoes.png](../assets/dr03_atualizacoes.png) |
| DR04 | Drivers | Problemas | [dr04_problemas.png](../assets/dr04_problemas.png) |
| DR05 | Drivers | Histórico | [dr05_historico.png](../assets/dr05_historico.png) |
| DB02 | Debloat | Revisão do checklist | [db02_checklist.png](../assets/db02_checklist.png) |
| AP01 | Aplicativos | Revisar desinstalação | [ap01_desinstalar.png](../assets/ap01_desinstalar.png) |
| TH01 | Início | Visão geral — Escuro | [th01_escuro.png](../assets/th01_escuro.png) |
| TH02 | Início | Visão geral — Claro | [th02_claro.png](../assets/th02_claro.png) |
| TH03 | Início | Visão geral — Alto contraste | [th03_contraste.png](../assets/th03_contraste.png) |

## Navegação
- Início: diagnóstico, quatro métricas, processos, drivers e atalhos. Não há mapa/controle de estacionamento.
- CPU: Visão geral, Estacionamento, Energia, Overclock e tuning, com ações independentes.
- Desempenho: GPU, memória, processos. Gaming: perfis, carga simultânea, latência, benchmark.
- Debloat: checklist por grupo, exclusões, prévia, recursos/tarefas, inicialização, serviços e armazenamento.
- Aplicativos: inventário e confirmação de desinstalação oficial; Edge dependente de suporte.
- Drivers: Visão geral, Ausentes, Atualizações, Problemas, Histórico; revisão individual e origem oficial.
- Sistema: privacidade, registro e diagnóstico. Recuperação: journal e restauração.
- Configurações: quatro temas (roxo padrão, neutro escuro, neutro claro e preto/branco), som opt-in, acessibilidade.
- OP01–03: prévia, execução e resultado; sem drivers, tuning, energia, estacionamento ou R2 automático.
- Todas as telas reais respeitam alto contraste do SO, teclado, 100–200% DPI e movimento reduzido. Não tratar imagens como execução.
