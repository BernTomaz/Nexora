# Nexora

Plataforma web para organizar documentos e consultar seu conteúdo com IA local. O Nexora recupera trechos da biblioteca selecionada e usa essas evidências para responder com referências verificáveis.

**Status:** fundação do MVP em andamento.

## O que o MVP deve entregar

- Login e gerenciamento de bibliotecas.
- Envio e processamento de PDF textual e TXT, com acompanhamento de status.
- Chat vinculado à biblioteca, com fontes por documento e página quando disponível.
- Histórico, auditoria básica e feedback sobre respostas.

## Executar a fundação localmente

Pré-requisitos: SDK .NET 10, Node.js 22.12+ da série 22, npm, Docker com Compose e PowerShell 7 para os comandos abaixo.

No PowerShell, a partir da raiz do repositório, escolha uma senha local forte e use o mesmo valor para o SQL Server e para a API. O exemplo `.env.example` lista as variáveis usadas pelo Compose. Os comandos abaixo configuram a senha apenas na sessão atual.

```powershell
$env:MSSQL_SA_PASSWORD = Read-Host "Senha local do SQL Server" -MaskInput
$env:MSSQL_PORT = '14333'

docker compose up -d --wait

$connection = [System.Data.Common.DbConnectionStringBuilder]::new()
$connection['Server'] = "localhost,$env:MSSQL_PORT"
$connection['Database'] = 'Nexora'
$connection['User ID'] = 'sa'
$connection['Password'] = $env:MSSQL_SA_PASSWORD
$connection['TrustServerCertificate'] = 'True'
$env:ConnectionStrings__Nexora = $connection.ConnectionString

dotnet tool restore
dotnet ef database update --project src/Nexora.Infrastructure --startup-project src/Nexora.Api
dotnet run --project src/Nexora.Api --urls http://localhost:5080
```

Em outro terminal, na raiz do repositório:

```powershell
Set-Location src/nexora-web
npm install
npm start
```

- [Interface Angular](http://localhost:4200) mostra o status retornado pela API.
- [Liveness](http://localhost:5080/health/live) verifica se a API está respondendo.
- [Readiness](http://localhost:5080/health/ready) verifica se a API consegue se conectar ao banco Nexora.
- A primeira migração cria o schema `nexora`. As tabelas de domínio serão adicionadas nas etapas funcionais.

Para parar o banco mantendo o volume, execute `docker compose down`.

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

Stack proposta: .NET 10, ASP.NET Core, Angular 21, SQL Server, EF Core, Microsoft.Extensions.AI, Ollama e Docker Compose.
