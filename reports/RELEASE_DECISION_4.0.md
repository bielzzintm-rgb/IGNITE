# IGNITE 4.0 — DECISÃO DE LIBERAÇÃO (RELEASE GATE)

- **Versão candidata**: `IGNITE 4.0.0-dev`
- **Classificação oficial**: **`DEV / RELEASE_BLOCKED` (Candidata a Homologação — Não Liberada para Distribuição Pública)**
- **Motivo objetivo**: A engenharia de software, segurança, arquitetura, execução real verificada, testes automatizados (37/37), testes ao vivo e empacotamento estão **aprovados**, porém **4 bloqueios estritamente externos** impedem a classificação "pronto para distribuição pública" segundo o protocolo rigoroso (`AGENTS.md`, `IGNITE_PROMPT_EXECUCAO_AUDITADA_v4.0.md`, Seção 23).

---

## 1. Critérios Atendidos com Evidência Real (`PASS`)
- Compilação `Release -warnaserror` nos 11 projetos: **0 avisos, 0 erros**.
- Suíte xUnit pós-auditoria: **37 / 37 PASS** (`20` Unit + `9` Integration reais no Windows + `8` Security adversariais).
- Validadores estáticos e de contrato do kit 4.0: `check_kit.py` **PASS**, `test_contracts_v4.py` **34/34 OK**, `test_negative_gates.py` **9/9 PASS**.
- Vulnerabilidades NuGet (diretas e transitivas): **0 CVEs**; Drivers de kernel proibidos: **`FORBIDDEN_DRIVERS=0`**.
- Auditoria Independente de Código e Segurança: **4/4 Críticos e 16/16 Altos remediados** e validados em regressão.
- Execução real do binário publicado (`IGNITE.exe` x64 self-contained + `Ignite.AdminBroker.exe`): `SMOKE_EXIT=0`, `RENDER_EXIT=0` (15 capturas reais), `WorkingSet` UI `77,0–78,2 MB`, modo bandeja `0,01–0,05%` CPU / `40,4–42,3 MB` WS.
- Empacotamento completo: `IGNITE_Setup_x64.exe` (Inno Setup 4.0), `IGNITE_v4.0.0-dev_Portable_win-x64.zip`, `IGNITE_v4.0.0-dev_ENTREGA_COMPLETA.zip` (validado em pasta limpa), SBOM e SHA-256.

---

## 2. Bloqueios Externos para Distribuição Pública (`BLOCKED`)
1. **Assinatura Authenticode Comercial (`AC36`, `AC74`, `AC103`)**: Nenhum certificado EV/OV/Azure Trusted Signing foi fornecido. O build permanece honestamente identificado como não assinado (`Dev Build — Unsigned`), sem certificados falsos e sem contorno ao SmartScreen.
2. **Feed HTTPS Público de Atualizações (`AC100`–`AC104`)**: `catalog/update_policy.json` mantém `configured: false`, `feed_url: null` e `pinned_manifest_key: null`. O app exibe `"Canal não configurado"` até o mantenedor publicar o repositório GitHub Releases e pinar a chave pública conforme `docs/MAINTAINER_UPDATE_SIGNING_GUIDE.md`.
3. **Homologação Destrutiva em VM Windows Limpa (`AC35`, `AC80b`, `AC92`–`AC93`)**: Testes de instalação/upgrade/desinstalação, persistência após reboot real, remoção real de apps e instalação real de drivers via WUA precisam ser executados em VM Windows descartável (nunca na máquina diária).
4. **Laboratório Multi-Hardware e Benchmarks de Jogos (`AC22`–`AC23`, `AC37`, `AC83b`, `AC90`)**: Necessário validar em hardware Intel, NVIDIA, notebook (AC/DC) e ≥ 5 pares de jogos reais com PresentMon ao vivo.

---

## 3. Como Desbloquear para `RELEASE_READY`
Seguir exatamente o guia [`docs/MAINTAINER_UPDATE_SIGNING_GUIDE.md`](../docs/MAINTAINER_UPDATE_SIGNING_GUIDE.md) para assinar `IGNITE.exe`, `Ignite.AdminBroker.exe` e `IGNITE_Setup_x64.exe`, configurar o feed HTTPS assinado e executar a checklist de VM limpa.
