# Nexora

Aplicação para organizar documentos em bibliotecas e consultá-los com IA local. As respostas incluem trechos do acervo como fontes e ficam salvas no histórico da conversa.

## Rodar localmente

Instale o SDK .NET 10, Node.js 22.12+ da série 22, PowerShell 7 e Ollama. Use um SQL Server existente ou Docker Compose.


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
dotnet run --project src/Nexora.Api --no-launch-profile --urls http://localhost:5081
```

Para iniciar pelo ▶ do Visual Studio, depois de configurar `ConnectionStrings__Nexora` no PowerShell conforme a opção de banco escolhida, salve a conexão nos User Secrets do projeto:

```powershell
dotnet user-secrets set 'ConnectionStrings:Nexora' "$env:ConnectionStrings__Nexora" --project src/Nexora.Api
```

O perfil `Nexora.Api` carrega essa configuração em `Development` e usa HTTP na porta `5081` e HTTPS na `57829`. A conexão fica no perfil do usuário do Windows. Com a abertura do navegador habilitada, `"launchUrl": "health/ready"` abre a verificação do banco.

### Iniciar o Angular

Em outro terminal, na raiz do repositório:

```powershell
Set-Location src/nexora-web
npm ci
npm start
```

O proxy em `src/nexora-web/proxy.conf.json` aponta as rotas `/health/**` e `/api/**` para a API na porta `5081`. O perfil do Visual Studio usa a mesma porta.

- [Interface Angular](http://localhost:4200) mostra o status retornado pela API.
- [Liveness](http://localhost:5081/health/live) verifica se a API está respondendo.
- [Readiness](http://localhost:5081/health/ready) verifica se a API consegue se conectar ao banco Nexora.

Para parar o banco mantendo o volume, execute `docker compose down`.

## Usar o Nexora

Com o Ollama em execução, baixe os modelos padrão.

```powershell
ollama pull embeddinggemma
ollama pull qwen2.5:1.5b
```

1. Crie uma conta no ambiente de desenvolvimento, entre e crie uma biblioteca.
2. Envie um TXT em UTF-8 ou PDF textual de até 1 MiB e clique em **Indexar**. PDFs aceitam até 100 páginas. Arquivos digitalizados dependem de OCR.
3. Crie uma conversa, envie uma pergunta e abra as fontes para conferir o documento e a página, quando disponível.
4. Reabra a conversa pelo menu lateral para consultar o histórico e avaliar as respostas.

O painel **Acervo** permite visualizar o texto extraído e excluir documentos. A exclusão retira o documento da busca e preserva as citações já salvas. Excluir uma conversa remove suas mensagens e auditoria. Excluir uma biblioteca remove também seus documentos, conversas e auditoria.

## Diagnóstico e testes

Com a API em `Development`, teste a conexão com o Ollama pela rota de diagnóstico.

```powershell
Invoke-RestMethod http://localhost:5081/api/dev/chat -Method Post -ContentType 'application/json' -Body '{"prompt":"O que é RAG?"}'
```

Configure o provedor por `Ollama__BaseUrl`, `Ollama__Model`, `Ollama__EmbeddingModel` e `Ollama__TimeoutSeconds`. O timeout padrão é 60 segundos. Em caso de carregamento inicial lento, ajuste para 240 segundos. Ao trocar o modelo de embeddings, reindexe os documentos.

```powershell
dotnet test Nexora.slnx
npm --prefix src/nexora-web run build
```

### Medir busca e geração localmente

Com os dois modelos padrão baixados e o Ollama em execução:

```powershell
node scripts/benchmark-rag.mjs
```

O script usa acervos sintéticos de 8, 32 e 96 trechos. A saída JSON por linha registra tempo de embeddings, ranking por cosseno, geração e tempo total. Também verifica se a fonte esperada foi recuperada, se a resposta contém o fato esperado e se o modelo se abstém quando o dado está ausente. A opção `NEXORA_BENCH_OLLAMA` altera o endereço do Ollama. O ensaio mede os componentes em memória e exclui a API do Nexora, o SQL Server e o Angular.

### Validar o RAG de ponta a ponta

Com o Angular, a API em `Development`, o SQL Server e o Ollama ativos, execute na raiz do repositório:

```powershell
node scripts/validate-rag-e2e.mjs
```

O script usa o proxy do Angular na porta 4200. Ele cria uma conta e uma biblioteca sintéticas no banco configurado pela API, indexa quatro documentos e valida ausência de evidência, instruções no documento, fontes conflitantes e persistência do histórico. Use um banco de desenvolvimento. A conta e os dados de teste ficam registrados para inspeção. O teste percorre as rotas usadas pelo Angular, e a validação visual no navegador é separada.

## Documentação

- [Visão e escopo](docs/visao.md)
- [Arquitetura](docs/arquitetura.md) e [fluxos](docs/fluxos.md)
- [Etapas](docs/etapas.md) e [decisões técnicas](docs/decisoes.md)
- [Segurança e qualidade](docs/seguranca-e-qualidade.md)
- [Índice da Wiki](docs/wiki/Home.md)
