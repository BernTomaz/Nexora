# Fluxos do MVP

## Ingestão de documentos

```mermaid
flowchart TD
    Upload["Enviar PDF textual ou TXT"] --> Validar["Autorizar e validar arquivo"]
    Validar --> Receber["Registrar documento recebido"]
    Receber --> Processar["Processando: extrair e dividir texto"]
    Processar --> Vetores["Gerar embeddings e indexar trechos"]
    Vetores --> Pronto["Concluído"]
    Processar --> Falha["Falhou"]
    Vetores --> Falha
```

O envio valida acesso à biblioteca, tamanho, extensão e conteúdo real. A extração mantém página quando possível. Apenas documentos concluídos entram nas consultas. A remoção deve deixar o documento imediatamente indisponível para recuperação e limpar seus trechos e vetores.

## Consulta RAG e agente consultor

```mermaid
flowchart TD
    Pergunta["Pergunta em uma biblioteca"] --> Acesso["Autorizar a consulta"]
    Acesso --> Busca["Gerar embedding e buscar trechos autorizados"]
    Busca --> Evidencia{"Há evidência suficiente?"}
    Evidencia -->|Sim| Resposta["Gerar resposta e validar referências"]
    Evidencia -->|Não| Limite["Informar falta de evidência"]
    Resposta --> Historico["Persistir conversa, fontes e execução"]
    Limite --> Historico
```

O agente consultor usa a busca documental como ferramenta. A API fornece um contexto limitado e valida se as referências apresentadas pertencem aos trechos recuperados. Cada execução registra o modelo, a duração, o estado e as ferramentas utilizadas. A interface apresenta a resposta e as referências e permite feedback.

A evolução pode introduzir pesquisador, analista, respondedor e supervisor. A comparação com o fluxo inicial deve medir fidelidade às fontes, latência e rastreabilidade.
