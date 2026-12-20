# IGNITE — Guia Rápido do Servidor de Atualizações (GitHub Releases + GitHub Actions)

O IGNITE consome atualizações diretamente por **HTTPS oficial do GitHub Releases** (`github.com` → `objects.githubusercontent.com`), validando assinatura criptográfica destacada **ECDSA P-256** (`manifest.json.sig`), anti-downgrade (`version` + `sequence`), tamanho exato e **SHA-256** antes de preparar a instalação.

---

## Ativação em 3 passos (sem pagar servidor)

### Passo 1 — Gerar o par de chaves ECDSA P-256 e configurar o canal
Execute no PowerShell dentro da pasta do projeto:

```powershell
# 1. Gera chave privada (guarde fora do Git!) e chave pública:
dotnet run --project tools/Ignite.ReleasePublisher -- keygen --out-dir C:\IgniteKeys

# 2. Configura config/update_channel.json com seu usuário/repositório GitHub e a chave pública pinada:
dotnet run --project tools/Ignite.ReleasePublisher -- configure `
  --repo SEU-USUARIO/IGNITE `
  --public-key C:\IgniteKeys\ignite_manifest_public.pem `
  --channel dev `
  --out config/update_channel.json
```

> **Importante**: nunca faça commit da pasta `C:\IgniteKeys` nem de `ignite_manifest_private.pem`.

### Passo 2 — Criar o repositório no GitHub e salvar o Secret
1. Crie um repositório público no GitHub (ex.: `https://github.com/SEU-USUARIO/IGNITE`).
2. Em **Settings → Secrets and variables → Actions → New repository secret**, crie:
   - Nome: `IGNITE_MANIFEST_PRIVATE_KEY_PEM`
   - Valor: o conteúdo completo do arquivo `C:\IgniteKeys\ignite_manifest_private.pem`.
   - *(Opcional futuro para remover alerta SmartScreen no canal `stable`)*: adicione também `AUTHENTICODE_PFX_BASE64` e `AUTHENTICODE_PFX_PASSWORD`.

### Passo 3 — Enviar o código e publicar a primeira versão
```powershell
git remote add origin https://github.com/SEU-USUARIO/IGNITE.git
git push -u origin main
git tag v5.6.0-dev
git push origin v5.6.0-dev
```

O workflow `.github/workflows/release-ignite.yml` compila automaticamente no Windows, executa os testes xUnit, gera o `IGNITE_Setup_x64.exe`, assina `manifest.json` + `manifest.json.sig` e publica tudo em:
`https://github.com/SEU-USUARIO/IGNITE/releases/latest/download/manifest.json`

A partir daí, qualquer usuário do IGNITE que clicar em **Sistema → Atualizações → Verificar atualizações** receberá a atualização automaticamente com barra de progresso real no loader do canto inferior esquerdo.

---

## Testando localmente no seu PC agora mesmo (sem precisar do GitHub)

```powershell
# Assinar o instalador atual apontando para http://127.0.0.1:5588:
dotnet run --project tools/Ignite.ReleasePublisher -- sign `
  --installer artifacts/installer/IGNITE_Setup_x64.exe `
  --version 5.6.0 --sequence 4 --channel dev `
  --base-url http://127.0.0.1:5588 `
  --private-key C:\IgniteKeys\ignite_manifest_private.pem `
  --out-dir dist-local-test

Copy-Item artifacts/installer/IGNITE_Setup_x64.exe dist-local-test/

# Subir servidor local de testes:
dotnet run --project tools/Ignite.ReleasePublisher -- serve --dir dist-local-test --port 5588
```
