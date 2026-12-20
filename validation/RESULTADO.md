# Auditoria pré-release IGNITE 5.1
Data: 18/12/2026
## Status da entrega
Especificação consolidada, estática e contratos sintéticos VALIDADOS. Produto e release Windows NÃO HOMOLOGADOS. Nenhum AC de produto marcado PASS. Sem fonte compilável do Antigravity, certificado/URL/chave, VM Windows, hardware de teste ou pacote de antivírus executado. A curadoria usou documentação oficial de ClamAV, FreshClam, YARA-X, Microsoft e referências herdadas. Os 161 endereços são inventário de curadoria, não afirmação de que todos foram novamente consultados ou que cada API suporta todo Windows. A revisão foi uma auditoria documental e rodada de testes separada, não avaliação independente de código real.
## Evidência executada
- Validador novo: PASS (152 AC, 94 ações propostas, 161 fontes, 30 módulos, 12 telas + atlas, hashes da base 4.0).
- Validador original 4.0: PASS (110 AC, 59 ações, 25 módulos, 21 telas + atlas).
- Contratos de 5.1: 36/36 testes sintéticos passaram (incluindo subcasos de identidade, assinatura, stale DB e posterior isolamento).
- Contratos herdados 4.0: 34/34 testes sintéticos passaram.
- Testes negativos: 11/11 casos de adulteração do catálogo ativo rejeitados; 9/9 casos do kit 4.0 rejeitados.
- 186 arquivos de baseline 4.0 integralmente preservados; inventário de hashes verificado. As tabelas das 59 ações e 110 AC originais preservadas exatamente.
- Mockups PNG decodificados e atlas inspecionado, ajustes de espaçamento na grade de ações rápidas; não representam captura de app funcionando.
- Todos os requisitos de produto continuam NOT_RUN, todas as aprovações false. Os modelos de contrato são em Python e apenas simulam regras; não leem/removem arquivos, não fazem scan, não executam reparos.
## Achados e controles
| ID | Nível | Achado | Decisão / status |
|---|---|---|---|
| A01 | P0 | Fonte real 4.0 não disponível | BLOCKED; inspecionar e build C# Release |
| A02 | P0 | Dependência anterior de Defender | Especificação corrigida: ClamAV independente, WSC/Defender opcionais, testes AC131–152; código pendente |
| A03 | P0 | Detecção confundida com remoção | Cofre separado R2 com handle/hash, cópia verificada e confirmação; revisão runtime pendente |
| A04 | P0 | Pacote/assinatura/licença | Manifesto exemplo deliberadamente inválido; release oficial, licença GPLv2/revisão, hash e certificado real obrigatórios |
| A05 | P0 | Proteção residente e concorrência de manutenção | Contratos bloqueiam desativação, fake realtime e execução no game/live/boot; teste real pendente |
| A06 | P1 | Reparos não curam todo malware | Triagem, recovery, SFC/DISM com readback, não prometer recuperação total |
| A07 | P1 | Incompatibilidades hardware, driver, tuning, updates | Gate matriz e capacidade real; não prometer suporte universal, feed/chaves reais exigidos |
| A08 | P1 | Benchmarks e efetividade | Logs antes/depois, testes pareados e P95/P99, sem FPS fabricado |
| A09 | P2 | UI simplificada | Nova área única Saúde, 5 subabas, 12 mockups, 4 temas preservados da base |
## Pendências de produto (gates bloqueantes)
| Item | Status |
|---|---|
| C# Release / EXE / instalador | BLOCKED — fonte e Windows |
| Teste real Windows e scan independente | BLOCKED — VM autorizada, pacotes e definições oficiais |
| Cofre, identidade real, crash, reinstalação | BLOCKED — implementação, auditoria e fault injection |
| Homologação hardware/drivers/tuning | BLOCKED — matriz física |
| Benchmarks de jogos e live | BLOCKED — capturas pareadas reais |
| Assinatura e atualizador web | BLOCKED — feed, chave, certificado reais, upgrade testado |
| Auditoria código-fonte final | BLOCKED — fonte final e reexecução |
Não há nota de efetividade mensurável sem os dados acima. Meta >=9 por área com evidência e rubrica de docs/05; 10/10 não equivale a garantia universal.

- ZIP de 251 arquivos: CRC, extração em diretório temporário e SHA-256 de todos os arquivos verificados; seis scripts reexecutados no pacote extraído.
