# Etapas de implementação

| Etapa | Entrega | Verificação |
| --- | --- | --- |
| A. Fundação | Solução .NET, Angular, SQL Server, EF Core, Compose, `.env.example`, health checks, convenções de erros e CI inicial | Ambiente sobe localmente e pipeline compila |
| B. IA local | Adaptador Ollama, configuração dos modelos, limites, timeout e testes com mocks | API responde com o modelo local e trata indisponibilidade |
| C. Documentos | Autenticação, bibliotecas, upload, extração PDF/TXT e estados | Usuário acompanha arquivo válido, inválido e com falha de processamento |
| D. RAG | Chunking, embeddings, índice vetorial e filtros por acesso | Busca retorna trechos do acervo autorizado com metadados |
| E. Agente consultor | Busca como ferramenta, contexto limitado, referências e auditoria | Fluxo responde com fontes ou informa evidência insuficiente |
| F. Interface Angular | Bibliotecas, documentos, chat, histórico, fontes e feedback | Usuário completa a jornada na interface |
| G. Qualidade e segurança | Conjunto de avaliação, isolamento, testes de falhas e conteúdo hostil | Resultados de relevância e fidelidade ficam registrados |
| H. Entrega | Testes, GitHub Actions, guia local, demonstração e avaliação de deploy | Outra pessoa consegue reproduzir a demonstração pelo README |

A fundação está em andamento. O marco será concluído após validar a compilação, a primeira migração e o fluxo Angular → API → SQL Server. Cada etapa deve registrar suas decisões e evidências de conclusão.
