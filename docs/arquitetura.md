# Arquitetura proposta

O MVP adota um monólito modular com frontend Angular e API ASP.NET Core. A aplicação orquestra ingestão, busca e resposta. A infraestrutura implementa persistência, extração, índice e integração com os modelos locais.

```mermaid
flowchart TB
    Web["Angular 21"] --> API["ASP.NET Core"]
    API --> App["Aplicação e domínio"]
    App --> Infra["Infraestrutura"]
    Infra --> SQL["SQL Server e EF Core"]
    Infra --> Vector["Índice vetorial"]
    Infra --> IA["Ollama"]
```

| Componente | Responsabilidade |
| --- | --- |
| Nexora.Api | Endpoints, autenticação, autorização e tratamento HTTP |
| Nexora.Application | Casos de uso e contratos de extração, busca e modelos |
| Nexora.Domain | Entidades, estados e regras de negócio |
| Nexora.Infrastructure | EF Core, extração de texto, índice vetorial e adaptadores de IA |
| nexora-web | Bibliotecas, documentos, chat, fontes, histórico e feedback |

Em desenvolvimento, o SQL Server pode rodar via Docker Compose ou em uma instância local do Windows. O adaptador de chat implementa `ILocalChat` e chama o Ollama via HTTP. A definição de armazenamento dos arquivos originais, execução em segundo plano e política de reprocessamento faz parte das decisões de implementação.

## Modelo de domínio inicial

| Entidade | Papel e relacionamentos |
| --- | --- |
| User | Identidade usada para autenticar e autorizar |
| KnowledgeBase | Biblioteca acessada pelo usuário autorizado |
| Document | Arquivo da biblioteca, com tipo, tamanho e estado |
| DocumentChunk | Trecho de um documento, com ordem e página quando disponível |
| Conversation | Conversa de um usuário em uma biblioteca |
| Message | Pergunta ou resposta de uma conversa |
| RetrievedSource | Trecho recuperado, referência e relevância da busca |
| AgentExecution | Modelo, duração, estado, fontes e ferramentas da execução |
| Feedback | Avaliação do usuário sobre uma resposta |

## Organização prevista

Os projetos .NET e a aplicação Angular ficarão em `src/`. Testes unitários e de integração ficarão em `tests/`. O Compose e o exemplo de variáveis de ambiente ficarão na raiz.
