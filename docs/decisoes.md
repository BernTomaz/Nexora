# Decisões técnicas

## Direção proposta

- Monólito modular para reduzir a operação inicial, com domínio separado da infraestrutura.
- O chat de desenvolvimento usa a API HTTP do Ollama por meio do contrato `ILocalChat`. A adoção de Microsoft.Extensions.AI pode ser avaliada quando houver requisitos de embeddings ou outros provedores.
- Um agente consultor com fluxo rastreável. Avaliar orquestração simples antes de adotar um framework de agentes.

## Em aberto

| Decisão | Evidência para fechar |
| --- | --- |
| Modelos de chat e embeddings | Medir fidelidade, latência e memória no hardware disponível |
| Índice vetorial | Provar filtros de autorização, persistência, execução local e backup |
| Extração de PDF | Testar preservação de páginas, documentos inválidos e PDFs sem texto |
| Chunking e recuperação | Comparar tamanhos, sobreposição e quantidade de resultados com perguntas de avaliação |
| Microsoft Agent Framework | Medir ganho de rastreabilidade e custo de adoção frente ao fluxo simples |
| Arquivos originais e processamento | Definir retenção, reprocessamento, consistência da exclusão e tratamento de falhas |

Referências do planejamento: [Ollama](https://ollama.com/), [.NET para IA](https://learn.microsoft.com/dotnet/ai/), [Angular](https://angular.dev/), [RAG](https://learn.microsoft.com/azure/search/retrieval-augmented-generation-overview) e [Microsoft Agent Framework](https://github.com/microsoft/agent-framework).
