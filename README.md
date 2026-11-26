# Nexora

Plataforma web para organizar documentos e consultar seu conteúdo com IA local. O Nexora recupera trechos da biblioteca selecionada e usa essas evidências para responder com referências verificáveis.

**Status:** planejamento do MVP. A aplicação e o ambiente local serão criados na etapa de fundação.

## O que o MVP deve entregar

- Login e gerenciamento de bibliotecas.
- Envio e processamento de PDF textual e TXT, com acompanhamento de status.
- Chat vinculado à biblioteca, com fontes por documento e página quando disponível.
- Histórico, auditoria básica e feedback sobre respostas.

## Documentação

| Página | Conteúdo |
| --- | --- |
| [Visão e escopo](docs/visao.md) | Objetivos, escopo e critérios de aceite |
| [Arquitetura](docs/arquitetura.md) | Componentes, responsabilidades e modelo de domínio |
| [Fluxos](docs/fluxos.md) | Ingestão, consulta RAG e agente consultor |
| [Etapas](docs/etapas.md) | Roteiro da fundação à demonstração |
| [Decisões](docs/decisoes.md) | Escolhas propostas e pontos a validar |
| [Segurança e qualidade](docs/seguranca-e-qualidade.md) | Isolamento, testes e avaliação |
| [Sobre](docs/sobre.md) | Descrição e tópicos do repositório |
| [Guia do projeto](docs/wiki/Home.md) | Índice preparado para a Wiki do GitHub |

Stack proposta: .NET 10, ASP.NET Core, Angular 20+, SQL Server, EF Core, Microsoft.Extensions.AI, Ollama e Docker Compose.
