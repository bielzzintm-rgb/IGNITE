# Distribuição, licenças e manutenção
## Build
Instalador x64 por Inno Setup candidato; publicar self-contained por RID separado (win-x64, win-arm64 quando validado), sem presumir single-file para dependências nativas; não prometer portátil se broker/serviço exige instalação. SDK/versões fixados, build Release, análise estática, restore locked, testes e CI Windows. Não distribuir artefatos de debug. Gerar checksums SHA-256 e SBOM (CycloneDX ou equivalente após validação).

## Confiança
Assinatura Authenticode para distribuição pública quando certificado disponível, assinatura do instalador/binários, timestamp e verificação; certificado confiável pode ter custo, não prometer publicação assinada grátis. Sem assinatura, marcar como beta interna e não instruir contornar SmartScreen. Updates opcionais por canal HTTPS com manifesto assinado, verificação de hash/versão, proteção contra downgrade e rollback do aplicativo, nunca alterar catálogo remoto sem revisão. Sem driver próprio.

## Licenças
Checar licença exata de cada tag/commit, transitivas, redistribuição de SDK/driver, notices e obrigação de disponibilizar código modificado quando aplicável. Win11Debloat MIT consta no repositório; LibreHardwareMonitor usa MPL-2.0 na fonte consultada, revisar arquivos específicos. Não copiar Quick CPU/ISLC proprietários sem autorização. Não incluir código externo apenas por estar no GitHub. Registrar decisão de arquitetura e marca; IGNITE é nome provisório, verificar INPI e mercados de distribuição antes de uso comercial.

## Operação pública
Página de suporte, canal de incidentes, política de privacidade, termos, política de atualização e versões suportadas. Coleta própria desativada; consentimento específico para enviar diagnóstico sanitizado. Revisão jurídica LGPD antes de publicação; não é parecer jurídico. Desinstalador próprio não deve alterar configurações alheias; perguntar sobre dados e oferecer recuperação de ajustes quando possível. Beta com grupo restrito e backups, expandir após evidências.

## Revisão 2.0
Ver docs/16_SIGNING.md. EXE direto é candidato; Store MSIX apenas após análise de capacidades. Assinatura pública obrigatória para release direto; não existe assinatura genérica legítima. WACK, VM e relatório de verificação. Sem drivers de kernel próprios ou de monitoramento adicionais. Atualizações oficiais F19 são fluxo separado, nunca instaladas pelo setup IGNITE. CI não assina sem identidade e aprovação reais.

## Revisão 3.1 — IGNITE
Leia docs/21_BRAND_MIGRATION.md a 33_RELEASE_CLOSURE.md. F19/F20, core parking, debloat granular e ciclo têm gates próprios AC41–AC76; 9 áreas/20 módulos. Regras de não distribuir driver de kernel próprio/de monitoramento preservadas; atualizações oficiais de driver de dispositivo exclusivamente F19, por seleção/consentimento e homologação. Tuning ativo não faz parte do primeiro release. Não aplique nenhuma mudança a host de desenvolvimento. Estado do produto NOT_RUN; revisão independente e entrega autocontida obrigatórias.

## Complemento normativo 3.1
Docs/28–33 e catalog/navigation.json prevalecem: CPU e Aplicativos próprias, mapa/controle de estacionamento apenas CPU/Estacionamento; quatro temas, drivers ausentes distintos de ofertas, checklist granular. AC01–AC76. Nenhuma alteração privilegiada no host de desenvolvimento nem PASS sem evidência.
