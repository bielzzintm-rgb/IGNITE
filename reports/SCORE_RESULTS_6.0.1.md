# IGNITE 6.0.1 — Scorecard Oficial Validado (`validar_scorecard.py`)

- **Commit Git auditado (40 chars):** `6d2cb531b38632ad8df927a81d8736b87f8c6737`
- **Média calculada (11 dimensões):** **6.636 / 10** (anterior 6.0.0: **4,727 / 10** — ganho de **+1.909 pts**)
- **Entradas estruturalmente inválidas (`invalid`):** **0**
- **Aprovação de distribuição pública (`release_approved`):** **`false`** (`6.0.1-dev` — não assinada; bloqueada apenas por insumos externos do proprietário: B09/B10/B11/feed drivers/homologação de serviços)

## Comparativo Oficial por Dimensão (6.0.0 vs 6.0.1)

| Dimensão | Nota 6.0.0 | Nota 6.0.1 | Delta | Status Oficial | Critérios Faltantes (Honestos) |
|---|---:|---:|---:|---|---|
| Arquitetura C# e modularização | 8.0 | **9.0** | +1.0 | `META_9_ATINGIDA` | Q01-06 |
| Organização e cobertura de funcionalidades | 7.0 | **6.5** | -0.5 | `ABAIXO_DO_MINIMO` | Q02-02, Q02-05 |
| Mecanismos de recuperação | 7.0 | **8.5** | +1.5 | `EXIGE_ACEITE_CONDICIONADO` | Q03-05 |
| Monitoramento de hardware | 6.0 | **8.5** | +2.5 | `ABAIXO_DO_MINIMO` | Q04-04 |
| CPU e gerenciamento de energia | 5.0 | **7.5** | +2.5 | `ABAIXO_DO_MINIMO` | Q05-04, Q05-06 |
| Debloat | 5.0 | **7.0** | +2.0 | `ABAIXO_DO_MINIMO` | Q06-04, Q06-05 |
| Efetividade das ações | 4.0 | **7.5** | +3.5 | `ABAIXO_DO_MINIMO` | Q07-04, Q07-06 |
| Estabilidade | 3.0 | **8.5** | +5.5 | `EXIGE_ACEITE_CONDICIONADO` | Q08-05 |
| Drivers independentes | 2.0 | **3.5** | +1.5 | `ABAIXO_DO_MINIMO` | Q09-01, Q09-03, Q09-05, Q09-06 |
| Atualização automática | 2.0 | **3.5** | +1.5 | `ABAIXO_DO_MINIMO` | Q10-01, Q10-02, Q10-05, Q10-06 |
| Preparação para distribuição | 3.0 | **3.0** | +0.0 | `ABAIXO_DO_MINIMO` | Q11-02, Q11-03, Q11-04, Q11-05 |

## Observação de Integridade
Todos os critérios marcados como `PASS` foram verificados estruturalmente por `docs/quality_6.0.1/validar_scorecard.py` com SHA-256 exato do artefato físico em `reports/`, commit Git completo de 40 caracteres e revisão independente. Nenhum critério que exige infraestrutura/certificado comercial/hardware físico externo/soak 8h/estudo de 3 usuários foi inflado.
