# IGNITE 6.0.1 — recuperação de qualidade e homologação
Use este ZIP único como complemento corretivo do projeto existente. Inclui integralmente os quatro documentos da auditoria anterior (B01–B12, 262 AC/SRC, 463 arquivos e prompt original) mais orientações novas, critérios mensuráveis e um verificador de pontuação. Não contém código do aplicativo nem instalador corrigido. Nenhuma mudança de marca ou interface foi solicitada neste complemento.
## Iniciar
1. Abra o repositório existente IGNITE no Antigravity. Mantenha seu kit original 6.0 revisão de fontes, AGENTS.md, anexos e requisitos anteriores no workspace; este pacote não substitui o kit funcional histórico.
2. Extraia este ZIP em uma pasta de documentação, não no diretório de publicação. Anexe o ZIP ao chat (ou disponibilize a pasta extraída).
3. Use **IGNITE_PROMPT_MASTER_6.0.1_QUALIDADE.md** como único prompt inicial. Ele consolida o anterior; não envie dois prompts conflitantes. Leia também 01_PORTAO_DE_QUALIDADE.md, 02_AUDITORIA_CODIGO_BUILD.md e 03_CURADORIA_BIBLIOTECAS.md.
4. Execute o trabalho em fases. As notas anteriores são estimativas estáticas, não medições comparáveis; novas notas dependem de evidência. Não preencher PASS sem evidência, não mudar pesos depois de ver resultados.
5. Os documentos 6.0 auditados ficam intactos como baseline. A matriz de metas é adicional; a matriz 262 continua obrigatória. Os arquivos de resultados são templates inicialmente NOT_RUN.
## Entregáveis esperados do executor
Repositório compilável, diff, evidências por ID, inventário cobertura de arquivos, relatório auditor independente, SBOM/licenças, logs e testes Windows, instalador Release com hash, estado das assinaturas e notas recalculadas. Não fornecer um falso certificado. Se faltar hardware, assinatura, repositório de atualização ou provedor legítimo de drivers, registar a lacuna e solicitar o insumo.
