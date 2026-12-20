# Avaliação preliminar da especificação (0–10)
Notas de maturidade do desenho, não resultado funcional ou probabilidade. Escala: 0 ausente; 5 definido com lacunas relevantes; 7 desenho e critérios claros; 9 implementação e evidência representativa; 10 homologação ampla documentada (não garantia universal). Sem produto compilado, nenhum item recebe 9/10.
| Área | Nota | Lacuna principal |
|---|---:|---|
| Arquitetura | 8 | IPC e recuperação a provar |
| UX/navegação | 8 | Testes de usabilidade |
| CPU/energia | 7 | Hardware e política de energia |
| GPU/hardware | 6 | Sensores sem drivers adicionais |
| RAM | 7 | Diagnóstico sob pressão real |
| Processos/inicialização | 7 | Consentimento e identidade de processo |
| Debloat/serviços | 6 | Dependências por build e rollback |
| Privacidade/Registro | 7 | Políticas e documentação por edição |
| Armazenamento/apps | 7 | Caminhos, arquivos em uso e uninstall |
| Gaming/Workload | 7 | Captura real e causalidade |
| Benchmark | 8 | Matemática especificada; dados reais ausentes |
| Latência/rede | 6 | ETW e condições de rede |
| Recuperação | 7 | Crash e mudanças externas |
| Compatibilidade | 6 | Matriz física/VM ainda não executada |
| Segurança/assinatura | 7 | Certificado, build e testes inexistentes |
| Instalação/distribuição | 6 | Identidade, WACK quando aplicável, VM |
| Auditoria e testes | 7 | Código final inexistente |
| Drivers | 7 | Inventário, ranking, oferta e rollback em hardware real |
| Tuning | 6 | Leitura e handoff; escrita ativa fora do primeiro release |
| Ciclo guiado | 8 | Progresso, cancelamento e journal precisam de integração |
Média simples = 6,90/10 (138/20), avaliação original da especificação 3.0 mantida como histórico. Revisar com evidência por função. Prontidão para publicação: BLOQUEADA; nota funcional real: N/D. Não confundir maturidade documental com implementação.

## Revisão 3.1 — IGNITE
Leia docs/21_BRAND_MIGRATION.md a 33_RELEASE_CLOSURE.md. F19/F20, core parking, debloat granular e ciclo têm gates próprios AC41–AC76; 9 áreas/20 módulos. Regras de não distribuir driver de kernel próprio/de monitoramento preservadas; atualizações oficiais de driver de dispositivo exclusivamente F19, por seleção/consentimento e homologação. Tuning ativo não faz parte do primeiro release. Não aplique nenhuma mudança a host de desenvolvimento. Estado do produto NOT_RUN; revisão independente e entrega autocontida obrigatórias.

## Complemento normativo 3.1
Docs/28–33 e catalog/navigation.json prevalecem: CPU e Aplicativos próprias, mapa/controle de estacionamento apenas CPU/Estacionamento; quatro temas, drivers ausentes distintos de ofertas, checklist granular. AC01–AC76. Nenhuma alteração privilegiada no host de desenvolvimento nem PASS sem evidência.

## Maturidade documental 3.1 (não nota funcional)
| Nova área | Nota de desenho | Evidência necessária |
|---|---:|---|
| CPU/energia e estacionamento separados | 8 | Índices, AC/DC, térmica, rollback e hardware |
| Drivers faltantes e ofertas | 8 | Dispositivo de teste, status CfgMgr32 e WUA real |
| Debloat checklist | 8 | Dependências, seleção, consentimento e falhas |
| Desinstalação oficial | 7 | VM por pacote/edição, pós-inventário e Edge suportado |
| Quatro temas | 8 | WPF real, UIA, estados, contraste efetivo e DPI |
| Fechamento de release | 7 | Fonte, SDK, VM e hardware ausentes |
Média deste delta = 46/6 = 7,67/10; não combinar com média anterior (áreas sobrepostas). Nota funcional N/D.
