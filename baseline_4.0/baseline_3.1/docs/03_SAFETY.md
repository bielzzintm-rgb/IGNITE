# Segurança, privacidade e recuperação
## Invariantes
- Bloquear mudanças em segurança, auditoria e componentes essenciais, mesmo que catálogo de terceiros sugira. Política corporativa/MDM é autoridade; sem contorno. Não limpar logs de segurança, desativar coleta de auditoria, alterar permissões de chaves protegidas ou elevar silenciosamente.
- Não permitir shell arbitrário, importação .reg automática, execução de script baixado, alterações de voltagem/clock/firmware, manipulação de driver, injeção em jogo, processos protegidos ou prioridade realtime.
- UI padrão sem admin. Broker elevado somente após UAC e escopo mínimo. Validar mensagens, caminhos canônicos e identidade; não seguir junction/reparse points em exclusões. Revalidar arquivo por handle e identidade antes de remover; rejeitar mudança entre análise e execução. Não tocar dados pessoais.
- Não habilitar ações automaticamente só porque a versão do Windows parece compatível. Validar edição, build, arquitetura, SID, política, dependências, estado atual, permissão e testes publicados.
- Dados locais, telemetria própria desativada por padrão, relatórios sem nome de usuário, paths pessoais, serial, token ou endereço de rede quando exportados sem opt-in. Retenção padrão 30 dias configurável, limpeza local.

## Níveis
R0 leitura; R1 ação reversível documentada; R2 impacto não totalmente reversível (temporários/desinstalação oficial) requer confirmação por item e teste dedicado; R3 proibido neste produto. Catálogo inicial não autoriza execução. Somente R1 homologada pode entrar em perfil gaming opt-in.

## Recuperação
Snapshot persistido antes de mudança; journal append-only lógico, integridade e acesso local restrito; testar corrupção e falha de energia simulada. Plano de energia: registrar GUID anterior; não apagar planos OEM. Registro: preservar tipo, existência e escopo, negar rollback se valor mudou fora do app. Remoção não possui rollback garantido; informar reinstalação oficial quando possível. Ponto de restauração é adicional, não backup de dados. Se acesso negado/VM sem restore, não fingir sucesso. Em falha parcial interromper novas mudanças e apresentar recuperação.

## Modelo de ameaças
Entradas não confiáveis: catálogo, saída de utilitários, caminho, nome de pacote, IPC, update, logs. Riscos: elevação local, command injection, symlink/TOCTOU, replay, downgrade, troca de binário, leak de dados, política corporativa, dependência comprometida. Mitigações: operações fixas tipadas; proteção de diretórios; assinatura e verificação de atualizações; validação de esquema; teste adversarial; sem aceitar comandos do usuário. Falhar fechado.

## Revisão 3.1 — IGNITE
Leia docs/21_BRAND_MIGRATION.md a 33_RELEASE_CLOSURE.md. F19/F20, core parking, debloat granular e ciclo têm gates próprios AC41–AC76; 9 áreas/20 módulos. Regras de não distribuir driver de kernel próprio/de monitoramento preservadas; atualizações oficiais de driver de dispositivo exclusivamente F19, por seleção/consentimento e homologação. Tuning ativo não faz parte do primeiro release. Não aplique nenhuma mudança a host de desenvolvimento. Estado do produto NOT_RUN; revisão independente e entrega autocontida obrigatórias.

## Complemento normativo 3.1
Docs/28–33 e catalog/navigation.json prevalecem: CPU e Aplicativos próprias, mapa/controle de estacionamento apenas CPU/Estacionamento; quatro temas, drivers ausentes distintos de ofertas, checklist granular. AC01–AC76. Nenhuma alteração privilegiada no host de desenvolvimento nem PASS sem evidência.
