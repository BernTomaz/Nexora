# Visão e escopo

O Nexora organiza documentos em bibliotecas pesquisáveis. O usuário faz perguntas em linguagem natural e recebe respostas fundamentadas no material da biblioteca. O projeto demonstra APIs, modelagem de domínio, persistência, processamento documental, embeddings, RAG, ferramentas, agentes, auditoria e testes.

## Escopo do MVP

- Autenticação e autorização com cadastro controlado ou administrador inicial.
- Criação, listagem, edição e exclusão de bibliotecas.
- Envio, acompanhamento de processamento e remoção de PDF textual e TXT.
- Busca semântica e chat por biblioteca, com referências aos trechos usados.
- Histórico de conversas e mensagens, registro de execuções e feedback.

## Critérios de aceite

- [ ] Usuário autenticado cria uma biblioteca, envia um arquivo válido e acompanha o processamento.
- [ ] A consulta ao arquivo processado responde com fontes verificáveis por documento, trecho e página, quando disponível.
- [ ] Sem evidência suficiente, o sistema comunica a limitação.
- [x] Histórico e auditoria básica são persistidos (fluxo automatizado; validação local com SQL Server pendente).
- [ ] Testes cobrem permissões, regras de negócio e falhas de integração.
- [ ] O ambiente local pode ser reproduzido seguindo o README.

OCR, novos formatos, treinamento de modelos, ações externas autônomas e arquitetura distribuída ficam fora do MVP.
