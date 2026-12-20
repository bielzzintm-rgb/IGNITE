# IGNITE 5.5 — KIT CONSOLIDADO
**Usar somente este ZIP + prompts/00_INICIAR.md**. Alternativamente usar o MASTER_PROMPT_IGNITE_5.5.md diretamente, não os dois como tarefas. Extraia ao lado do repo 4.0 real e preserve fonte/dados; nenhuma instalação ou alteração de Windows é feita pelo ZIP.
- Catálogo ativo: 32 módulos, 117 ações (duas rotas legadas retiradas), 212 AC, 215 fontes, 11 áreas + Configurações. Todas ações não homologadas, AC NOT_RUN.
- docs/01–05 e 07–09: Saúde, segurança, Rede/DNS, perfis de jogos e regressão 4.0; docs/10–15: alterações 5.5, CPU, drivers, métricas, design, gate.
- assets/, assets_rede_jogos/, assets_55/ e baselines: imagens de referência da experiência inteira; protótipos com dados ilustrativos, não screenshots do software.
- baseline_5.1.1_delta: cópia exata de arquivos anteriores editados + hashes; históricos 5.1/4.0/3.1 preservados. Em conflito, versão 5.5 prevalece. Não execute builders/validadores antigos no catálogo ativo.
- validation/run_55.py: validação consolidada, restaura baseline por hash e testa contratos. Relatório validation/RESULTADO_55.md.
- Prompt mestre manda executar compilação, testes Windows e hardware, benchmarks e auditoria C# na pasta real. Nenhum deles foi executado por este kit. Não há feed/servidor/chave real, binários de drivers/ClamAV, certificado nem promessa de FPS. 
