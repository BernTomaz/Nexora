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

**A. Fundação validada localmente.** O fluxo Angular → API → SQL Server foi verificado com o banco no Docker. A migração `20261130000000_InitialSchema` também foi confirmada na instância local do Windows pelo histórico do EF Core. A inicialização pelo Visual Studio foi validada nessa instância. O resultado do CI da `main` para estas alterações ainda precisa ser confirmado.

**B. Integração com IA local validada.** O endpoint `POST /api/dev/chat` retornou uma resposta do `qwen2.5:1.5b` via Ollama. Os 10 testes com o provedor simulado passaram. O primeiro carregamento do modelo levou cerca de 93 segundos no teste local e houve uma chamada com timeout após 120 segundos. Uma chamada posterior respondeu, mas apresentou um erro factual. Seguem abertas a avaliação de latência, memória e fidelidade e a escolha do modelo de embeddings.

**C. Documentos em andamento.** O fluxo inclui cadastro em desenvolvimento, login, logout, bibliotecas vinculadas à conta autenticada e upload de TXT em UTF-8 e PDF textual com extração durante o envio. PDFs sem texto extraível precisam de OCR, que continua pendente.

**D. Primeiro fluxo de RAG implementado para TXT.** A aplicação indexa documentos existentes sob demanda, persiste os embeddings por documento e modelo e responde a perguntas com trechos da biblioteca selecionada. A avaliação com modelos reais deve medir qualidade da recuperação, latência e fidelidade das respostas.


**E. Agente consultor em funcionamento inicial.** Conversas e mensagens persistidas por biblioteca, fontes, três perguntas recentes como contexto, auditoria por tentativa e feedback. O Angular permite criar, reabrir e consultar conversas. A validação de fidelidade com Ollama real e a avaliação de latência continuam pendentes.

**F. Interface Angular aprimorada.** Espaço de trabalho responsivo com menu lateral, chat, fontes expansíveis, visualização do texto extraído, criação, renomeação e exclusão de bibliotecas e conversas, exclusão de documentos, confirmação de ações destrutivas e estados de processamento.
