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

## Andamento

- **A e B.** Fundação validada localmente e integração com Ollama exercitada com o modelo real e em testes simulados.
- **C e D.** Bibliotecas, upload de TXT e PDF textual e busca semântica por acervo disponíveis.
- **E e F.** Conversas persistentes, fontes, feedback, auditoria e gerenciamento do acervo no Angular.
- **G.** Avaliar fidelidade das respostas e latência com o Ollama real e um conjunto representativo de documentos.
- **H.** Verificar o pipeline e reproduzir a instalação e a demonstração a partir do README.
