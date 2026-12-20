# Registry Inspector e auditoria de desempenho
## Distinção
Registro (Registry) armazena configuração. Auditoria de segurança registra eventos conforme políticas e SACLs. A política de auditoria não é uma ferramenta de FPS. IGNITE preserva sua configuração; não reduz, limpa ou oculta eventos de segurança. Inventário de políticas somente leitura quando autorizado, sem copiar conteúdo sensível.

## Implementação
Microsoft.Win32.RegistryKey / RegistryView.Registry32 e Registry64; CsWin32/RegGetValue quando necessário; RegNotifyChangeKeyValue para monitoramento limitado de mudanças, sem varredura contínua da hive. Tratar HKCU por SID do usuário real, HKLM com privilégio mínimo; broker não deve confundir HKCU elevado com usuário alvo. Registrar valor ausente versus zero, tipo DWORD/QWORD/string/multi/binary e acesso negado. Não exportar hives inteiras ou segredos; snapshot somente de valores allowlisted. Notificação invalida cache; não constitui histórico completo nem identifica autoria.

## Matriz de curadoria
| Família | Política inicial | Justificativa |
|---|---|---|
| Preferências documentadas de interface/privacidade | Candidata a R1 após testes; preferir UI/API oficial | Pode melhorar experiência, não implica FPS. |
| MMCSS / SystemResponsiveness e prioridades multimídia | Somente leitura e documentação | Parâmetros de agendamento com semântica específica; não há ganho universal comprovado. |
| NetworkThrottlingIndex, TCP ACK/Nagle e hacks de rede | Não escrever | Evidência insuficiente para jogos em geral; risco de regressão. |
| GameDVR/captura e overlays | Mostrar estado quando via API suportada; abrir configuração oficial | Depende de uso; testar sem captura ativa. |
| HAGS e otimizações de janela | Mostrar estado/encaminhar configuração oficial quando disponível | Dependente de GPU, driver, build e jogo; medir A/B. |
| HPET, dynamic tick, BCD e temporizadores globais | Proibido alterar | Impactos amplos e evidência não universal. |
| Pagefile, memory management e cache hacks | Somente diagnóstico | Não desativar paginação nem purgar cache como rotina. |
| Mitigações CPU, Defender, UAC, políticas de auditoria, logs | Proibido alterar | Segurança e rastreabilidade. |
| Limpadores de registro genéricos e arquivos .reg de fóruns | Proibido importar/executar | Não há prova de ganho generalizado; risco de corrupção. |

## Descobrir alterações existentes
Inventariar apenas chaves documentadas que integram o catálogo, apresentar origem provável (política, preferência, valor presente, padrão desconhecido), comparar com baseline de uma VM equivalente ou snapshot anterior. Não rotular toda diferença como ruim. Não é possível recuperar autoria ou valor anterior sem histórico; não presumir configuração de fábrica. Permitir exportar relatório redigido, nunca chaves sensíveis. Para auditoria de desempenho real usar WPR/ETW com captura autorizada, métricas DPC/ISR, CPU e hard faults, não desabilitar auditoria de segurança.

## Critérios de escrita futura
Fonte primária por valor e build; teste em Home/Pro quando aplicável, tipo/escopo correto, política efetiva, snapshot, permissão, reinicialização, A/B, rollback compare-and-swap, sem valores mágicos. Nenhum ajuste de Registro genérico habilitado nesta entrega. Se documentação não existir, marcar experimental somente leitura ou rejeitado.

## Complemento normativo 3.1
Docs/28–33 e catalog/navigation.json prevalecem: CPU e Aplicativos próprias, mapa/controle de estacionamento apenas CPU/Estacionamento; quatro temas, drivers ausentes distintos de ofertas, checklist granular. AC01–AC76. Nenhuma alteração privilegiada no host de desenvolvimento nem PASS sem evidência.
