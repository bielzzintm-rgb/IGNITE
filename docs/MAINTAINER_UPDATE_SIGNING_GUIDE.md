# IGNITE 4.0 — GUIA DO MANTENEDOR: ASSINATURA AUTHENTICODE, FEED HTTPS E HOMOLOGAÇÃO EM VM

Este guia descreve exatamente os passos externos necessários para transformar o build **`IGNITE 4.0.0-dev` (`DEV / RELEASE_BLOCKED`)** em uma distribuição pública homologada (**`RELEASE_READY`**) sem SmartScreen e com atualizações in-app assinadas (`F25`).

---

## 1. Assinatura Digital Authenticode (SmartScreen / Confiança Windows)

O IGNITE 4.0 **não utiliza certificados autoassinados ou genéricos**. Para eliminar alertas de "Editor desconhecido" no SmartScreen:

1. **Adquirir certificado legítimo** via uma das rotas oficiais:
   - **Azure Trusted Signing** (recomendado para desenvolvedores independentes/empresas: assinatura em nuvem com reputação imediata no SmartScreen); ou
   - Certificado **Code Signing EV** ou **OV** emitido por CA confiável (DigiCert, Sectigo, GlobalSign).
2. **Assinar os 3 binários na ordem correta** usando `scripts/sign.ps1` ou `signtool.exe` (Windows SDK `10.0.26100.0` já instalado):
   ```powershell
   # 1. Assinar executáveis publicados ANTES de compilar o Inno Setup
   signtool sign /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 /n "NOME_DO_PUBLICADOR" artifacts\publish\win-x64\IGNITE.exe
   signtool sign /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 /n "NOME_DO_PUBLICADOR" artifacts\publish\win-x64\Ignite.AdminBroker.exe

   # 2. Compilar o instalador Inno Setup 4.0
   ISCC.exe installer\IGNITE.iss

   # 3. Assinar o instalador final
   signtool sign /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 /n "NOME_DO_PUBLICADOR" artifacts\installer\IGNITE_Setup_x64.exe

   # 4. Validar cadeia completa + timestamp
   signtool verify /pa /v artifacts\installer\IGNITE_Setup_x64.exe
   ```

---

## 2. Configuração do Canal Oficial de Atualizações (`F25`)

O motor `AppUpdaterService` já implementa verificação criptográfica completa (**ECDSA P-256/P-384** ou **RSA-PSS SHA-256**, anti-downgrade SemVer, anti-replay `sequence`, HTTPS allowlist, SHA-256, `WinVerifyTrust` com revogação e SQLite Online Backup).

1. **Gerar par de chaves ECDSA P-256** offline (guarde a chave privada em cofre/HSM/GitHub Secrets — nunca commite no repositório!):
   ```powershell
   openssl ecparam -name prime256v1 -genkey -noout -out ignite_update_private.pem
   openssl ec -in ignite_update_private.pem -pubout -out ignite_update_public.pem
   ```
2. **Pinar a chave pública e o URL do feed** em `AppUpdaterService` / configuração de release:
   - `Configured = true`
   - `FeedUrl = "https://github.com/<ORG>/<REPO>/releases/latest/download/manifest.json"`
   - `PinnedManifestKey = <conteúdo PEM de ignite_update_public.pem>`
   - `CurrentAppBuildInfo.PublisherPolicy = "CN=<EXATO_CN_DO_CERTIFICADO_AUTHENTICODE>"` (ou thumbprint SHA-256 de 64 hex chars).
3. **Gerar e assinar `manifest.json` a cada release** (campos obrigatórios em `catalog/update_manifest_example.json`, com `example_only: false`, `sequence` estritamente crescente e `expires_utc` válido):
   ```powershell
   openssl dgst -sha256 -sign ignite_update_private.pem manifest.json | openssl base64 -A > manifest.json.sig
   ```
4. **Publicar no GitHub Releases**: enviar `IGNITE_Setup_x64.exe`, `manifest.json` e `manifest.json.sig`.

---

## 3. Checklist de Homologação em VM Windows Limpa (Sem SDK)

Execute em uma VM Windows 10 22H2 e uma VM Windows 11 24H2 limpas (snapshot prévio):
1. Instalar `IGNITE_Setup_x64.exe` (verificar zero erros, atalhos opcionais, nenhum driver `.sys`).
2. Abrir `IGNITE.exe` sem `.NET SDK` instalado e confirmar telemetria real + `Ignite.AdminBroker --self-check`.
3. Testar `CP02` (Máximo desempenho CA) + `CP01` (Core Parking CA) + `F06` (Inicialização HKCU) → **reiniciar a VM** → reabrir IGNITE e confirmar estado `Persistido` no Action Ledger + reversão `Compare-and-Swap` em `F17`.
4. Ativar `F23` (Iniciar com Windows + Minimizar para bandeja) → fazer logoff/logon → confirmar início silencioso na bandeja sem roubo de foco → desativar e confirmar remoção de `HKCU\...\Run\IGNITE`.
5. Testar upgrade `3.1.0 -> 4.0.0` (e `4.0.0 -> 4.0.1` via `F25`) verificando integridade do SQLite journal e backup pré-update.
6. Desinstalar via Configurações do Windows e confirmar remoção limpa do diretório de instalação e de `HKCU\...\Run\IGNITE`, preservando `%LOCALAPPDATA%\IGNITE` para segurança do usuário.
