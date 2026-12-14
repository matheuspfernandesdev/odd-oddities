# Architecture Decision Record - Republicacao de Posts Pendentes e Ciclo de Vida do Token Meta

## Status

Aceito

## Contexto

Em 12/11/2026 o token Meta expirou (erro 190, "Session has expired"). O pipeline continuou gerando texto e imagem a cada execucao, mas toda publicacao falhava no passo `InstagramApi`: 13 posts (23 a 35) ficaram com imagem no MinIO e sem publicacao ate 10/12/2026.

A investigacao mostrou tres lacunas na implementacao do [ADR-006](./ADR-006-token-criptografado.md):

1. `TokenRenewalService` nunca era chamado.
2. `MetaInstagramPublishingAdapter` lia o token apenas da configuracao (`META_ACCESS_TOKEN`), nunca do banco.
3. `TokenEncryptionService` nao podia ser construido: `TokenEncryptionConfiguration` nao era registrada e o codigo exigia Base64 de 32 bytes, enquanto a documentacao pede 32 caracteres.

Alem disso, um post que falhava na publicacao ficava `Failed` para sempre e o pipeline seguia gerando conteudo novo, com custo e sem retorno.

## Decisao

### Token

- A cada execucao do pipeline, antes de qualquer passo, `ITokenRenewalPort.RenewTokenIfNeededAsync` roda (RF-03). Uma falha na renovacao nao interrompe o pipeline.
- `IMetaAccessTokenProvider` entrega o token em uso: o token renovado, guardado criptografado em `SystemSettings`, enquanto ele derivar do token configurado; caso contrario, o token configurado. O adaptador Meta usa somente o provedor.
- A validade do token configurado e desconhecida ate um refresh bem-sucedido devolver `expires_in`. O refresh e tentado a cada execucao ate la (a Meta so renova tokens com mais de 24 horas). Depois, so quando faltarem menos de 14 dias.
- `META_ACCESS_TOKEN_SOURCE_HASH` guarda o SHA-256 do token configurado do qual o token guardado deriva. Se o token configurado mudar (reautorizacao manual), o token guardado e ignorado e o novo passa a valer. Sem isso, um token guardado antigo sobrescreveria silenciosamente o token novo.
- Qualquer falha ao ler ou descriptografar o token guardado volta para o token configurado.
- `TOKEN_ENCRYPTION_KEY` aceita 32 caracteres ou Base64 de 32 bytes e e validada no primeiro uso, nao na construcao do servico.

### Republicacao

- No inicio de cada execucao, se existir um post elegivel, ele e republicado no lugar de gerar conteudo novo. Os passos de texto e imagem se pulam quando o contexto ja traz o post e a imagem.
- Elegivel: `Status = Failed`, `FailureStep = InstagramApi`, com imagem e **sem registro em `Publications`**. Um registro em `Publications` significa que a Meta chegou a criar o container e o post pode estar no ar. Esses casos exigem revisao manual.
- Ordem: `UpdatedAt` crescente. Um post que falha de novo recebe novo `UpdatedAt` e vai para o fim da fila, entao um post com problema proprio nao trava os demais.
- Ao publicar, os campos de falha (`FailureStep`, `FailureReason`, `ErrorCode`, `FailureDetails`) sao limpos.
- Cadencia: um post por execucao, agendada ou via `/run`.

## Consequencias

**Positivas**

- O token renova sozinho e sobrevive a reinicios. Trocar o token configurado volta a funcionar sem mexer no banco.
- Uma falha de publicacao nao descarta conteudo nem gera custo de geracao enquanto houver fila.

**Negativas e limitacoes**

- Enquanto houver fila, nenhum conteudo novo e gerado.
- A deteccao de duplicidade (BR-004, BR-005) e o balanceamento de categorias consideram apenas posts publicados. Posts gerados durante uma sequencia de falhas nao enxergam uns aos outros e podem repetir historia ou categoria. A fila deve ser revista antes de ser publicada.
- Se o processo cair entre `media_publish` e a gravacao do post (alguns segundos), o post continua `Failed` sem registro em `Publications` e seria republicado, duplicando a publicacao no Instagram.
- Para tirar um post da fila sem apaga-lo, limpe o `FailureStep` dele.
