# Guia de Assinatura Digital para Windows 11 (Smart App Control e SmartScreen)

## Por que o Windows 11 bloqueou o instalador?

Em instalações limpas do Windows 11 (22H2, 23H2, 24H2 e 25H2), o recurso **Controle Inteligente de Aplicativos (Smart App Control)** vem ativado por padrão.

Ele avalia todo executável baixado da internet (*Mark-of-the-Web*). Se o `.exe` não possuir **assinatura digital Authenticode emitida por Autoridade Certificadora pública confiável** (ou reputação prévia da Microsoft), o Windows 11 **bloqueia a execução sem oferecer o botão "Executar assim mesmo"**.

> **Importante:**
> - **Certificados autoassinados (*self-signed*) NÃO funcionam** em outros computadores — o Smart App Control e o SmartScreen continuam bloqueando.
> - **Não existe (nem é seguro) "contornar" o Smart App Control por código.** A solução legítima e permanente é assinar os binários antes de distribuir.

---

## Opção 1 (Recomendada): Microsoft Artifact Signing (antigo Azure Trusted Signing)

É o serviço oficial da própria Microsoft, mais acessível (~US$ 9,99/mês no plano Basic) e com **confiança imediata no Windows 11 Smart App Control e no Microsoft Defender SmartScreen** (sem precisar acumular meses de reputação como em certificados OV tradicionais).

### Passo a passo
1. No Portal do Azure, crie uma conta de **Artifact Signing** (*Code Signing Account*), conclua a validação de identidade (Individual ou Organização) e crie um **Certificate Profile** do tipo `Public Trust`.
2. Instale o **Windows 10/11 SDK** (componente *Windows SDK Signing Tools for Desktop Apps* — fornece o `signtool.exe`) e o pacote cliente `Microsoft.Trusted.Signing.Client` (`Azure.CodeSigning.Dlib.dll`).
3. Crie um arquivo local fora do Git (por exemplo, `C:\Users\Admin\.ignite-keys\artifact_signing_metadata.json`):
   ```json
   {
     "Endpoint": "https://eus.codesigning.azure.net",
     "CodeSigningAccountName": "SUA-CONTA-ARTIFACT-SIGNING",
     "CertificateProfileName": "SEU-PERFIL-PUBLIC-TRUST"
   }
   ```
4. Autentique sua sessão do Azure (`az login`) e execute o pipeline de 2 etapas integrado em `scripts/sign.ps1`, que assina:
   - `artifacts\publish\win-x64\IGNITE.exe`
   - `artifacts\publish\win-x64\Ignite.AdminBroker.exe`
   - `unins000.exe` (desinstalador interno via `SignedUninstaller=yes` do Inno Setup — evita bloqueio na desinstalação sob Smart App Control!)
   - `artifacts\installer\IGNITE_Setup_x64.exe`

   ```powershell
   .\scripts\sign.ps1 -Stage BuildSignedInstaller -ArtifactSigningMetadata "C:\Users\Admin\.ignite-keys\artifact_signing_metadata.json"
   .\scripts\sign.ps1 -VerifyOnly
   ```
5. Gere o `manifest.json` + `manifest.json.sig` com o novo `IGNITE_Setup_x64.exe` assinado e publique no GitHub Releases.

---

## Opção 2: Certificado Code Signing OV/EV tradicional (Certum, DigiCert, Sectigo)

Se você já possuir um certificado OV/EV instalado no Windows Certificate Store ou em token USB/HSM:

```powershell
.\scripts\sign.ps1 -Stage BuildSignedInstaller -Thumbprint "<SHA1_DO_CERTIFICADO>"
.\scripts\sign.ps1 -VerifyOnly
```

---

## Opção 3: Publicação na Microsoft Store (MSIX)

Para distribuição pela Microsoft Store (que também resolve PCs configurados em **Modo S** ou **"Somente Microsoft Store"**), o pacote MSIX é assinado automaticamente pela própria Microsoft durante a publicação no Partner Center.
