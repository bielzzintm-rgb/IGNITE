# Matriz de compatibilidade e providers
A documentação .NET indica Windows 11 e versões específicas Windows 10 LTSC/Enterprise; isso não certifica IGNITE. Suporte comercial do SO e runtime deve ser revisto antes de cada release.

| Plataforma | Prioridade | Gate de publicação |
|---|---|---|
| Windows 11 x64 Home/Pro em builds suportadas (24H2/25H2 e demais aplicáveis) | P0 | VM por build/edição anunciada; equipamento físico Intel e AMD; verificação de atualização e recuperação. |
| Windows 11 x64 Enterprise | P1 | Políticas MDM/GPO, conta padrão, não violar regras gerenciadas. |
| Windows 11 ARM64 | P1 | Build ARM64 real, dependências nativas auditadas, hardware ARM; módulos incompatíveis indisponíveis. |
| Windows 10 LTSC/Enterprise em suporte | P1 | Verificar versão exata e runtime; testar separadamente; não prometer Windows 10 comum. |
| Windows sem suporte, Server, 32 bits, Wine | Não anunciado | Mensagem clara, sem alteração. |

## Hardware
Intel/AMD x64 desktop/notebook, híbridos e não híbridos, >64 lógicos quando possível; NVIDIA/AMD/Intel GPU, iGPU/dGPU múltiplas, GPU ausente, VM sem sensores; ARM64 representativo. HDD/SATA/NVMe, 4–64+ GB RAM, bateria/AC, sleep/resume, multi-monitor, 100–200% DPI. HVCI ativo permanece ativo; não desativar para acessar sensor. Sensor indisponível vira N/D. Não depender de WMI para todo tick.

## Feature gating
Todos os adapters implementam ProbeAsync e retornam motivo estável. API ausente, driver antigo, pacote não removível, permissão negada, política efetiva, build desconhecida, conflito ou sensor inacessível: bloquear escrita e explicar. Ação só aparece elegível se implementação + ambiente + evidência de teste publicada corresponderem. Detectar conflitos sem desinstalar automaticamente Quick CPU/ISLC ou aplicativos OEM. Não alterar dispositivos gerenciados.

## Releases
Matriz granular por action ID, build/edição, arquitetura, hardware, driver, resultado, commit, evidência. Estado inicial de toda plataforma: PENDENTE. Rótulo suportado só após testes. Não adicionar plataforma inteira com base em um teste de UI.

**Regra prevalente 2.0:** não empacotar drivers de kernel próprios ou adicionais de monitoramento; atualização de driver de dispositivo somente pelo fluxo oficial, separado e consentido de F19. Sensor indisponível permanece N/D.

## Revisão 3.1 — IGNITE
Leia docs/21_BRAND_MIGRATION.md a 33_RELEASE_CLOSURE.md. F19/F20, core parking, debloat granular e ciclo têm gates próprios AC41–AC76; 9 áreas/20 módulos. Regras de não distribuir driver de kernel próprio/de monitoramento preservadas; atualizações oficiais de driver de dispositivo exclusivamente F19, por seleção/consentimento e homologação. Tuning ativo não faz parte do primeiro release. Não aplique nenhuma mudança a host de desenvolvimento. Estado do produto NOT_RUN; revisão independente e entrega autocontida obrigatórias.

## Complemento normativo 3.1
Docs/28–33 e catalog/navigation.json prevalecem: CPU e Aplicativos próprias, mapa/controle de estacionamento apenas CPU/Estacionamento; quatro temas, drivers ausentes distintos de ofertas, checklist granular. AC01–AC76. Nenhuma alteração privilegiada no host de desenvolvimento nem PASS sem evidência.
