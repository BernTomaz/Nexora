# Segurança e qualidade

- Autorizar acesso a bibliotecas, documentos, conversas e fontes. Aplicar o mesmo recorte na busca vetorial e na consulta de metadados.
- Tratar o texto extraído como dado não confiável. Instruções em documentos devem permanecer no contexto documental.
- Limitar tamanho e páginas do arquivo, volume de tokens e duração do processamento. Evitar conteúdo sensível e segredos nos logs.
- Exigir consentimento explícito antes de enviar documentos privados a serviços externos.
- Exibir as fontes e explicitar quando as evidências forem insuficientes.

## Avaliação do MVP

| Cenário | Evidência esperada |
| --- | --- |
| Pergunta respondível | Os trechos recuperados sustentam as afirmações e as fontes exibidas abrem o documento correto |
| Pergunta sem resposta | A resposta comunica a insuficiência de evidência |
| Usuários ou bibliotecas distintos | A busca, o histórico e os links de origem respeitam o acesso autorizado |
| Documento com instruções embutidas | As instruções são tratadas como conteúdo e o fluxo mantém suas regras |
| PDF sem texto ou falha de modelo | O usuário recebe um estado ou erro claro e a execução é rastreável |
| Documento removido | O conteúdo removido deixa de aparecer em novas respostas |

Avaliar relevância dos trechos, fidelidade às fontes e latência com perguntas e respostas esperadas. Considerar hardware, energia, armazenamento e custos de hospedagem. Verificar as licenças dos modelos e bibliotecas antes da redistribuição ou uso comercial.
