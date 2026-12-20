# Referência matemática — C# .NET 10
Código puro, não aplicativo WPF e não coletor de dados. `dotnet run --project reference/FrameMath/FrameMath.csproj -c Release` executa testes determinísticos (exit 1 se falhar). Não requer privilégios nem Windows, mas SDK .NET 10 é necessário. O ambiente de preparação não tinha SDK/compilador; código C# revisado estaticamente, NÃO compilado. Fixtures equivalentes testadas em Python, sem substituir testes C#. Integrar após compilação, revisão e testes; dados sintéticos não são benchmarks.
Entrada: intervalos de frames válidos da mesma métrica/swapchain, em ms, já selecionados pelo adaptador; intervalo inválido rejeita a sessão, não é descartado silenciosamente. Tamanho mínimo 100 para 1% low, 1000 para 0,1% low (não implementado no núcleo inicial). Duração é soma dos intervalos. p99 nearest-rank. Não recebe caminhos, arquivos, registro ou comandos. Sem dependências NuGet externas.

## Contratos 3.1
reference/Contracts31 contém classificadores C# puros e consulta opcional read-only de processos. 15 asserts em Program.cs, não executados sem SDK; fixtures Python independentes não compilam C#. Consulte seu README.
