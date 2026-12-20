# IGNITE 4.0 — Kit autocontido de evolução do aplicativo existente
Estado: especificação e protótipos, não distribuição compilada. Dossiê 3.1.0-dev fornecido pelo usuário é evidência declarada, não fonte reexecutada. Não começar do zero.
1. Abra o repositório real do Antigravity, preserve o commit e fonte existente C#/.NET 10/WPF. Extraia este ZIP como pasta separada de requisitos.
2. Leia AGENTS.md e MASTER_PROMPT_IGNITE_4.0.md, docs ativos 01–12 e catálogos ativos. A pasta baseline_3.1 é o histórico íntegro das 76 AC, regras, assets, referências e scripts; NÃO use o prompt antigo como ordem de execução. Preservar o que não mudou. AC04/53/54/50/51/52 explicitamente refinados no catálogo 4.0; regras de segurança continuam.
3. O catálogo 4.0 inclui AC01–AC110, novos módulos e capacidades; todos NOT_RUN para o novo commit. Dossiê relata 56 PASS/20 BLOCKED no commit anterior, sem IDs/logs individuais. Não herdar aprovação automática.
4. Fonte oficial do release: GitHub Releases com repositório configurado pelo mantenedor; não há URL real ou publicação ainda. Sem certificado e assinatura, updater público bloqueado.
5. UI: imagens em assets/, todas exemplos ilustrativos. Pranchas 3.1 em baseline_3.1/assets são históricas; manter subpáginas e aplicar novo shell a todas. O print mencionado pelo usuário não foi anexado; usei referência 3.1 disponível.
6. Execute python validation/check_kit.py e python validation/test_contracts_v4.py e python validation/test_negative_gates.py (especificação e fixtures). No repo real, compilar e testar Windows, homologar e fechar cada gate.
7. Use somente o prompt desta versão no Antigravity; fonte real separada, não substituir o projeto por arquivos deste kit.
