# HANDOFF — IGNITE 6.0.1-dev

## Estado Atual
- **Branch:** `master` (backup pré-6.0.1 preservado em `backup/ignite-6.0-pre-6.0.1` no commit `da94c4a`)
- **Commit de Código 6.0.1:** `6d2cb531b38632ad8df927a81d8736b87f8c6737`
- **Todos os bloqueadores técnicos de código (`B01`–`B08`) e os 13 achados da auditoria independente foram corrigidos, testados (`157/157` xUnit + `200/200` ciclos live STA stress no host e na Sandbox limpa) e reverificados (`0` P0 / `0` P1 / `0` P2).**

## Insumos Externos Pendentes do Proprietário para Atingir Liberação Pública (`>= 9,0/10` nas 11 dimensões)
1. **Certificado Authenticode Comercial (EV/OV) (`B10` / `Q11-02`):** Para assinar `IGNITE.exe`, `Ignite.AdminBroker.exe`, DLLs próprias e `IGNITE_Setup_x64.exe` com timestamp RFC 3161 (`scripts/` + `docs/16_SIGNING.md`).
2. **Infraestrutura HTTPS de Atualização do App (`B09` / `Q10-01..02`):** Domínio/repositório HTTPS de produção e par de chaves ECDSA P-256 dedicado para publicar `manifest.json` + `.sig` via `Ignite.ReleasePublisher` e configurar `config/update_channel.json`.
3. **Catálogo Curado Licenciado de Drivers (`Q09-01, Q09-03, Q09-05, Q09-06`):** Feed HTTPS licenciado com pacotes oficiais de fabricantes + chave ECDSA dedicada separada em `config/driver_catalog.json`.
4. **Homologação de Candidatos de Serviços (`Q06-04, Q06-05`):** Aprovação explícita por build/edição para popular `default_services_write_allowlist` em `catalog/service_selection_policy.json` (hoje conscientemente `[]` — deny-by-default).
5. **Laboratório Físico Multi-Hardware, Jogos+Live e Qualidade Contínua (`B11` / `Q02-02/05`, `Q04-04`, `Q05-04/06`, `Q07-04/06`, `Q08-05`, `Q11-03/05`):**
   - Máquinas físicas Intel + AMD + NVIDIA + notebooks (AC/DC) e Windows 10 22H2 / Windows 11 22H2-24H2 com teste de DPI 100–200% e leitor de tela.
   - 5 pares contrabalanceados de benchmark A/B/C/D em jogos + gravação/live.
   - Sessão de soak contínuo de 8h.
   - Estudo UX moderado com >= 3 avaliadores independentes e drills de recuperação independentes.
   - Reprodução de build em segunda máquina limpa (`Q01-06` / `Q11-05`).
6. **Pack Lite (opcional, referência histórica):** Senha legítima ou scripts em texto puro caso o proprietário ainda deseje inspecionar as 15 entradas criptografadas de `Pack Lite Xerife Tech.exe`.

## Modelo Recomendado para Próxima Etapa
- **Provisionamento de feeds/assinatura/CI:** Gemini rápido ou Claude Sonnet (tarefas de configuração/pipeline com os segredos do proprietário fora do repositório).
- **Revisão final pré-release pública:** Claude Opus ou auditor independente após fechamento de `B09`–`B11`.
