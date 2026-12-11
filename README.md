# Nexora

Plataforma web para organizar documentos e consultar seu conteúdo com IA local. O Nexora recupera trechos da biblioteca selecionada e usa essas evidências para responder com referências verificáveis.

**Status:** fundação validada localmente, chat de desenvolvimento testado com Ollama real e fluxo de login, bibliotecas e upload de TXT implementado.

## O que o MVP deve entregar

- Login e gerenciamento de bibliotecas.
- Envio e processamento de PDF textual e TXT, com acompanhamento de status.
- Chat vinculado à biblioteca, com fontes por documento e página quando disponível.
- Histórico, auditoria básica e feedback sobre respostas.

## Executar a fundação localmente

Pré-requisitos incluem SDK .NET 10, Node.js 22.12+ da série 22, npm e PowerShell 7. Use uma instância SQL Server existente ou o Docker Compose.

### Escolher o SQL Server

**Instância local no Windows.** Na raiz do repositório, configure o nome da instância que você usa no SSMS. A conta Windows precisa ter permissão para criar o banco ou aplicar a migração em um banco existente.

```powershell
$env:ConnectionStrings__Nexora = 'Server=SEU_SERVIDOR;Database=Nexora;Integrated Security=True;TrustServerCertificate=True'
```

**Docker Compose.** Na raiz do repositório, escolha uma senha na primeira execução. Se o volume já foi inicializado, use a senha existente do `sa`. O arquivo `.env.example` lista as variáveis do Compose. Os comandos abaixo configuram a senha apenas na sessão atual.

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
```

### Aplicar a migração e iniciar a API

Na aba em que você configurou a conexão, execute os comandos na ordem. Aguarde a migração concluir antes de iniciar a API.

```powershell
dotnet tool restore
dotnet ef database update --project src/Nexora.Infrastructure --startup-project src/Nexora.Api
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet run --project src/Nexora.Api --no-launch-profile --urls http://localhost:5080
```

Para iniciar pelo ▶ do Visual Studio, depois de configurar `ConnectionStrings__Nexora` no PowerShell conforme a opção de banco escolhida, salve a conexão nos User Secrets do projeto:

```powershell
dotnet user-secrets set 'ConnectionStrings:Nexora' "$env:ConnectionStrings__Nexora" --project src/Nexora.Api
```

O perfil `Nexora.Api` carrega essa configuração em `Development` e usa HTTP na porta `5080` e HTTPS na `57829`. A conexão fica no perfil do usuário do Windows. Com a abertura do navegador habilitada, `"launchUrl": "health/ready"` abre a verificação do banco.

### Iniciar o Angular

Em outro terminal, na raiz do repositório:

```powershell
Set-Location src/nexora-web
npm install
npm start
```

O proxy em `src/nexora-web/proxy.conf.json` aponta as rotas `/health/**` e `/api/**` para a API na porta `5080`. O perfil do Visual Studio usa a mesma porta.

- [Interface Angular](http://localhost:4200) mostra o status retornado pela API.
- [Liveness](http://localhost:5080/health/live) verifica se a API está respondendo.
- [Readiness](http://localhost:5080/health/ready) verifica se a API consegue se conectar ao banco Nexora.
- A primeira migração cria o schema `nexora`. A migração `AccountsAndLibraries` cria `nexora.Users` e `nexora.Libraries`. Confira as migrações aplicadas em `dbo.__EFMigrationsHistory`.

Para parar o banco mantendo o volume, execute `docker compose down`.

## Testar login e bibliotecas

Depois de aplicar as migrações, abra o Angular e use **Criar uma conta**. A API habilita esse cadastro em `Development`. Use uma senha de 12 a 128 caracteres, entre e crie uma biblioteca. Saia, entre com outra conta e confira que a nova sessão tem a própria lista de bibliotecas. A API responde `404` ao consultar por ID uma biblioteca que pertence a outra conta.

O login usa cookie de sessão HTTP-only. O Angular obtém o token antifalsificação em `GET /api/auth/session` e envia o cabeçalho `X-CSRF-TOKEN` nas operações que alteram estado. O provisionamento de contas para produção fica para uma etapa posterior.

## Enviar documentos

Aplique as migrações para criar `nexora.Documents`. Entre na aplicação, selecione uma biblioteca e envie um arquivo `.txt` em UTF-8 de até 1 MiB. A interface exibe **Processando…** durante o envio e **Processado** depois que o texto extraído é salvo no SQL Server. Arquivos inválidos são rejeitados com uma mensagem.

O upload também aceita PDF textual de até 1 MiB e 100 páginas. A extração preserva as páginas para a citação, e um PDF sem texto extraível recebe uma mensagem sobre OCR. A extração ocorre durante o upload.

## Perguntar sobre documentos da biblioteca

Com o Ollama em execução, baixe os modelos:

```powershell
ollama pull embeddinggemma
ollama pull qwen2.5:1.5b
```

1. Aplique a migração `DocumentSearchIndex` usando o comando de atualização do banco acima e reinicie a API.
2. Entre no Angular, abra uma biblioteca e clique em **Indexar para busca** em um TXT ou PDF. O mesmo fluxo funciona para TXTs que já estavam no banco.
3. Em **Pergunte à biblioteca**, crie uma conversa e envie uma pergunta sobre o documento. A API cita o trecho e a página original em PDFs ou informa que a evidência é insuficiente.

O índice usa embeddings do Ollama e armazena os vetores no SQL Server. A API ordena os trechos por similaridade de cosseno em memória, uma abordagem inicial para bibliotecas pequenas. Configure o modelo de embeddings com `Ollama__EmbeddingModel`. Ao mudar o modelo, indexe novamente os documentos na interface. A indexação é acionada por documento e roda na própria requisição.

O perfil de desenvolvimento do Visual Studio dá ao Ollama até 240 segundos por chamada para permitir o carregamento inicial dos modelos. Se iniciar a API com `--no-launch-profile`, defina `$env:Ollama__TimeoutSeconds = '240'` na mesma aba antes de executar `dotnet run`.

## Conversas, histórico e auditoria

Aplique a migração `ConversationsAndAudit` antes de iniciar a API. Na biblioteca, crie uma conversa, faça uma pergunta e depois uma pergunta complementar. Selecione outra conversa ou reabra a anterior para consultar o histórico e avaliar a resposta como útil ou não útil.

As mensagens, fontes e feedback ficam em `nexora.Messages`; a sessão fica em `nexora.Conversations`. Cada tentativa válida registra modelo configurado, modelo de embeddings, duração, ferramenta e estado em `nexora.AgentExecutions`. O histórico usa as três últimas perguntas com fontes apenas como contexto, nunca como evidência. A resposta continua restrita aos documentos autorizados. A interface lista até 100 conversas e as 100 mensagens mais recentes por conversa.

A API mantém o endpoint anterior de perguntas avulsas para compatibilidade. O fluxo de conversas registra falhas do provedor, mas não garante registro de pedidos cancelados pelo cliente.

## Gerenciar o espaço de trabalho

O menu lateral organiza bibliotecas e conversas; a área central exibe o chat e o painel Acervo permite visualizar o texto extraído, indexar e excluir documentos. As fontes de cada resposta ficam em painéis expansíveis.

Bibliotecas e conversas podem ser renomeadas. Para excluir, confirme o aviso da interface: excluir uma biblioteca remove seu acervo, conversas e auditoria; excluir uma conversa remove mensagens e auditoria; excluir um documento remove seu texto e índice, mas preserva as respostas e citações já gravadas no histórico. Nenhuma dessas operações exige uma nova migração.

## Testar o chat local

Com o Ollama em execução e a API iniciada com o perfil de desenvolvimento, baixe o modelo inicial e envie uma pergunta:

```powershell
ollama pull qwen2.5:1.5b
Invoke-RestMethod http://localhost:5080/api/dev/chat -Method Post -ContentType 'application/json' -Body '{"prompt":"Responda em uma frase: o que é RAG?"}'
```

Configure outro endereço, modelo ou timeout com `Ollama__BaseUrl`, `Ollama__Model` e `Ollama__TimeoutSeconds`. Os padrões são `http://localhost:11434`, `qwen2.5:1.5b` e 60 segundos. A rota aceita até 2.000 caracteres e limita a geração a 256 tokens. O chat de desenvolvimento ainda não consulta documentos.

Se o primeiro pedido retornar `504`, teste o modelo com `ollama run qwen2.5:1.5b "Responda com uma saudação."` e repita o POST com o modelo carregado.

Execute `dotnet test Nexora.slnx` para verificar o fluxo de chat com respostas simuladas do Ollama, incluindo timeout e indisponibilidade.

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

Stack em uso: .NET 10, ASP.NET Core, Angular 21, SQL Server, EF Core, Ollama e Docker Compose.
