---
name: ignite-release-gate
description: Validação incremental, auditoria e gates de release IGNITE 5.1.
---
Leia AGENTS, docs/05 e catálogo ativo. Crie rastreabilidade e checkpoints. Verifique compatibilidade, privilégio mínimo, ação tipada, consentimento, estado antes/depois, rollback ou aviso irreversível. Proíba execução automática de scans/mutações pesadas e desativação de proteção. Faça testes negativos, build, VM e hardware autorizado, EICAR benigno em VM isolada, matriz de regressão, auditoria independente quando viável. Não transformar teste de contrato em homologação. Registre achados P0/P1/P2, arquivo/linha, evidência, correção/reteste. Marque BLOCKED onde faltar prova. Release público bloqueado se gate obrigatório não demonstrado.
