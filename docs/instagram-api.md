# Tutorial: Instagram Graph API - Passo a Passo do Zero

Este tutorial cobre todo o caminho necessario para configurar o **Instagram Graph API** para um perfil **Business** ou **Creator**, gerar um **token de longa duracao** e manter o acesso funcionando para o Worker do Odd Oddities.

**Versao da API utilizada neste tutorial:** `v26.0` (verifique a versao mais recente em https://developers.facebook.com/docs/graph-api/changelog)

---

## 1. Pre-requisitos

- Conta pessoal no Instagram.
- Pagina no Facebook (a conta do Instagram sera vinculada a ela).
- Perfil do Instagram convertido para **Business** ou **Creator**.
- Conta de desenvolvedor na Meta (mesma conta do Facebook).

---

## 2. Converter o Instagram para Business/Creator

1. Abra o Instagram no celular.
2. Va em **Configuracoes > Conta > Trocar para conta profissional**.
3. Escolha **Empresa** ou **Criador de conteudo**.

**Importante:** O Instagram **nao obriga** a vincular uma Pagina do Facebook neste momento. O vinculo sera feito manualmente no proximo passo.

---

## 3. Criar Pagina no Facebook (se ainda nao existir)

1. Acesse https://www.facebook.com/pages/create.
2. Escolha **Empresa ou marca** ou **Comunidade ou figura publica**.
3. Preencha:
   - Nome da pagina (ex: "Odd Oddities").
   - Categoria (ex: "Entretenimento").
   - Descricao curta.
4. Clique em **Criar pagina**.

**Nota:** Voce precisa de uma conta no Facebook para criar a pagina. Use a mesma conta que sera usada no Meta for Developers.

---

## 4. Vincular Instagram a Pagina do Facebook

**Atencao:** O caminho mudou! Nao e mais em "Configuracoes".

1. Abra o Instagram no celular.
2. Toque no seu **perfil** (icone embaixo a direita).
3. Toque em **"Editar perfil"**.
4. Role para baixo ate **"Informacoes comerciais publicas"** (se for conta comercial) ou **"Informacoes do perfil"** (se for criador).
5. Toque em **"Pagina"**.
6. Toque em **"Conectar ou criar"**.
7. Toque em **"Entrar no Facebook"** e faca login com a conta que criou a pagina.
8. Escolha a pagina e toque em **"Conectar"**.

---

## 5. Criar App no Meta for Developers

1. Acesse https://developers.facebook.com/apps/creation/.
2. Clique em **Criar um app**.
3. Em **Caso de uso**, selecione **Gerenciar mensagens e conteudo no Instagram**.
4. Em **Tipo de app**, selecione **Business**.
5. Preencha:
   - Nome do app (ex: "Odd Oddities Automation").
   - Email de contato.
   - Conta comercial (Business Manager) - opcional nesta etapa.
6. Clique em **Criar app**.
7. Confirme a senha do Facebook.

**Nota:** Ao escolher o caso de uso "Gerenciar mensagens e conteudo no Instagram", o produto Instagram Graph API e adicionado automaticamente ao app.

---

## 6. Adicionar a conta do Instagram como Tester

1. No menu lateral esquerdo, clique em **"Funcoes do app"** (icone de pessoa).
2. Clique em **"Funcoes"**.
3. No canto superior direito, clique em **"Adicionar pessoas"**.
4. Na janela que abrir, selecione a aba **"Instagram testers"** (nao "Testadores" comum).
5. Digite seu **nome de usuario do Instagram** (sem o @).
6. Selecione a conta correta e envie o convite.
7. O status ficara como "Pending" ate o convite ser aceito.

---

## 7. Aceitar o convite no Instagram

**Atencao:** O convite **nao aparece no aplicativo do celular**! So funciona no navegador do computador.

1. Abra o navegador do **computador**.
2. Acesse https://www.instagram.com.
3. Faca login na conta que voce adicionou como tester.
4. Clique no icone de engrenagem (ou va em **Configuracoes**).
5. Va em **Permissoes do site > Apps e websites**.
6. Clique em **"Convites do Testador"**.
7. Aceite o convite do app "Odd Oddities Automation".

Depois que aceitar, volte ao painel do Meta e o status deve mudar de "Pending" para "Active".

---

## 8. Obter App ID e App Secret

1. No painel do app, va em **Configuracoes > Basico**.
2. Copie:
   - **ID do aplicativo** (sera `META_APP_ID`).
   - **Chave Secreta do aplicativo** (clique em "Mostrar" e copie; sera `META_APP_SECRET`).
3. Armazene ambos em local seguro (GitHub Actions Secrets).

**Exemplo:**
```
META_APP_ID = 4620156194935086
META_APP_SECRET = abc123def456...
```

---

## 9. Gerar Token de Acesso e Obter Instagram User ID

O fluxo antigo usava o Graph API Explorer, mas agora e mais direto pelo painel do app.

### Via "Casos de uso" (fluxo novo e recomendado)

1. No menu lateral, clique em **"Casos de uso"**.
2. Clique em **"Personalizar"** ao lado de "Gerenciar mensagens e conteudo no Instagram".
3. Procure a secao **"Configuracao da API com login do Instagram"**.
4. Expanda o passo **"2. Gerar tokens de acesso"**.
5. Clique em **"Adicionar conta"** ou **"Generate access token"**.
6. Faca login com a conta do Instagram Business.
7. O token sera gerado e a resposta JSON mostrara:

```json
{
  "access_token": "IGQV...",
  "user_id": 17841401234567890
}
```

8. **Copie o `access_token`** (sera usado como `META_ACCESS_TOKEN` temporario).
9. **Copie o `user_id`** (sera usado como `INSTAGRAM_USER_ID`).

**Nota importante:** O token gerado pelo painel "Casos de uso" pode ja ser de longa duracao (60 dias) ou ter formato incompativel com o endpoint tradicional `ig_exchange_token`. O metodo correto para verificar e renovar e usar o endpoint `refresh_access_token` (descrito no Step 10).

---

## 10. Verificar e Renovar o Token

O token gerado no passo anterior precisa ser verificado. Use o endpoint de **refresh** para confirmar se e de longa duracao e obter um token renovado:

```text
GET https://graph.instagram.com/refresh_access_token
  ?grant_type=ig_refresh_token
  &access_token=<TOKEN_DO_PAINEL>
```

**Exemplo pratico:**
```text
GET https://graph.instagram.com/refresh_access_token?grant_type=ig_refresh_token&access_token=IGAA...EXEMPLO_TOKEN_REDACTED
```

### Possiveis resultados:

| Resultado | Significado | Acao |
|-----------|-------------|------|
| Retorna novo token com `expires_in: ~5184000` | Token e de longa duracao (60 dias) | ✅ Use o token retornado no `.env` |
| Erro "Token not yet eligible" | Token e de longa duracao mas tem menos de 24h | ✅ Use o token original, aguarde 24h para renovar |
| Erro "Token expired" | Token expirou | ⚠️ Gere novo token no painel imediatamente |
| Erro "Invalid token" | Token invalido | ⚠️ Gere novo token no painel |

**Resposta de sucesso:**
```json
{
  "access_token": "IGAA...EXEMPLO_TOKEN_REDACTED",
  "token_type": "bearer",
  "expires_in": 5181717,
  "permissions": "instagram_business_basic,instagram_business_content_publish,instagram_business_manage_messages,instagram_business_manage_insights,instagram_business_manage_comments"
}
```

**Nota:** O `expires_in` de ~5184000 segundos equivale a aproximadamente 60 dias. O token retornado e o `META_ACCESS_TOKEN` para producao.

**Por que nao usar `ig_exchange_token`?** O endpoint `https://graph.instagram.com/access_token?grant_type=ig_exchange_token` foi feito para tokens OAuth tradicionais. Tokens gerados pelo painel "Casos de uso" podem ter formato incompativel, retornando erro 452 "Session key invalid". Use sempre `refresh_access_token` para tokens do painel.

---

## 11. Definir escopo das permissoes

Para esta POC, as permissoes necessarias sao:

- `instagram_business_basic`
- `instagram_business_content_publish`

A Meta pode exigir **App Review** para permissoes avancadas. Para uso pessoal publicando apenas na propria conta Business, normalmente o acesso funciona com o token gerado via fluxo acima.

As permissoes incluidas no token podem ser verificadas na resposta do endpoint `refresh_access_token` (campo `permissions`).

---

## 12. Testar o token

Verifique se o token esta funcionando corretamente:

```text
GET https://graph.instagram.com/me?fields=id,username&access_token=<TOKEN_LONGO>
```

**Exemplo pratico:**
```text
GET https://graph.instagram.com/me?fields=id,username&access_token=IGAA...EXEMPLO_TOKEN_REDACTED
```

Resposta esperada:

```json
{
  "id": "17841400000000000",
  "username": "odd.oddities"
}
```

Se retornar o `id` e `username`, o token esta valido e funcionando.

---

## 13. Testar publicacao manual

### Passo 1: Criar a midia

```text
POST https://graph.instagram.com/v26.0/<INSTAGRAM_USER_ID>/media
  ?image_url=<URL_PUBLICA_HTTPS>
  &caption=Hello world
  &access_token=<TOKEN_LONGO>
```

**Exemplo pratico:**
```text
POST https://graph.instagram.com/v26.0/17841400000000000/media?image_url=https://example.com/test.jpg&caption=Teste de publicacao&access_token=IGAA...EXEMPLO_TOKEN_REDACTED
```

**Nota:** A `image_url` deve ser uma URL publica acessivel via HTTPS. A Meta precisa conseguir baixar a imagem para publicar.

Resposta:

```json
{
  "id": "<CREATION_ID>"
}
```

### Passo 2: Publicar a midia

Use o `creation_id` retornado no passo anterior:

```text
POST https://graph.instagram.com/v26.0/<INSTAGRAM_USER_ID>/media_publish
  ?creation_id=<CREATION_ID>
  &access_token=<TOKEN_LONGO>
```

**Exemplo pratico:**
```text
POST https://graph.instagram.com/v26.0/17841400000000000/media_publish?creation_id=17841401234567890&access_token=IGAA...EXEMPLO_TOKEN_REDACTED
```

### Passo 3: Acompanhar o status

A publicacao e assincrona. Verifique o status:

```text
GET https://graph.instagram.com/v26.0/<CREATION_ID>?fields=status_code&access_token=<TOKEN_LONGO>
```

**Exemplo pratico:**
```text
GET https://graph.instagram.com/v26.0/17841401234567890?fields=status_code&access_token=IGAA...EXEMPLO_TOKEN_REDACTED
```

Possiveis valores de `status_code`:

| Status | Significado |
|--------|-------------|
| `IN_PROGRESS` | A midia esta sendo processada. Faca polling a cada 5-10 segundos. |
| `PUBLISHED` | Sucesso! A midia foi publicada no Instagram. |
| `ERROR` | Falha na publicacao. Verifique a URL da imagem e as permissoes. |

`status_code = PUBLISHED` significa sucesso.

---

## 13b. Publicar Reels (video) — MVP 2

Reels usam **os mesmos endpoints** de publicacao de imagem (`graph.instagram.com/v26.0`), com duas diferencas: `media_type=REELS` e `video_url` em vez de `image_url`, e **polling maior** (video demora minutos, nao segundos). **Nenhuma permissao nova** e necessaria (`instagram_business_content_publish` ja cobre Reels).

### Passo 1: Criar o container do Reels

```text
POST https://graph.instagram.com/v26.0/<INSTAGRAM_USER_ID>/media
  ?media_type=REELS
  &video_url=<URL_PUBLICA_HTTPS>
  &caption=<CAPTION>
  &access_token=<TOKEN_LONGO>
```

A `video_url` deve ser uma URL publica HTTPS (a Meta faz cURL dela) — o Worker usa a mesma URL pre-assinada do MinIO (24 h) ja usada para imagens. Arquivos pequenos (~3–5 MB) sao aceitos diretamente; `upload_type=resumable` so e necessario para arquivos grandes.

### Passo 2: Acompanhar o processamento (polling maior)

```text
GET https://graph.instagram.com/v26.0/<CREATION_ID>?fields=status_code&access_token=<TOKEN_LONGO>
```

Video processa mais devagar: o Worker faz polling com `ReelsContainerPollingIntervalSeconds` (30 s) ate `MaxReelsContainerPollingAttempts` (10 → cobre ~5 min), esperando `IN_PROGRESS` → `FINISHED`. So depois de `FINISHED` publica.

### Passo 3: Publicar

```text
POST https://graph.instagram.com/v26.0/<INSTAGRAM_USER_ID>/media_publish
  ?creation_id=<CREATION_ID>
  &access_token=<TOKEN_LONGO>
```

**Especificacoes de Reels (verificadas 2026-09):** MP4/MOV (moov atom no inicio), codec H.264/HEVC, audio AAC ≤ 48 kHz, 23–60 FPS, aspect ratio 0.01:1–10:1 (9:16 recomendado), duracao **3 s a 15 min**, ≤ 300 MB, largura ≤ 1920 px. O video do Worker (Seedance 480p 9:16, 5–8 s, H.264/AAC) atende com folga.

---

## 13c. Ler e responder comentarios — MVP 2 (requer permissao extra)

O MVP 2 le comentarios dos ultimos posts para transformar sugestoes de tema em post, com credito ao autor, e responde agradecendo. Usa `graph.instagram.com` (mesmo dominio), mas **exige a permissao `instagram_business_manage_comments`**, que o token padrao (`basic` + `content_publish`) **nao carrega**.

### Ler comentarios

```text
GET https://graph.instagram.com/v26.0/<IG_MEDIA_ID>/comments
  ?fields=id,text,timestamp,from{username}
  &limit=50
  &access_token=<TOKEN_LONGO>
```

Retorna ate 50 comentarios top-level por pagina (pagina por `after`), em ordem cronologica reversa (mais recentes primeiro). Nao ha filtro por timestamp server-side; o Worker filtra client-side e por idempotencia (`CommentId` unico).

**Sintaxe dos sub-campos:** use chaves (`from{username}`, field expansion). `from.username` e rejeitado pela API com erro 2500 (`Syntax error ... Expected "("`), porque o ponto e a sintaxe de modificadores (`.limit(5)`). Validado contra a API real em dezembro/2026.

### Responder um comentario

```text
POST https://graph.instagram.com/v26.0/<COMMENT_ID>/replies
  ?message=Thanks for the suggestion!
  &access_token=<TOKEN_LONGO>
```

### Permissao e fallback

- **Permissao necessaria:** `instagram_business_manage_comments` (alem de `instagram_business_basic`).
- **Sem a permissao:** a Meta retorna `OAuthException` codes **10/190/3** ("Application does not have permission"). O Worker trata isso como **fallback**: loga `WARNING: comment permission missing — skipping comment suggestion step`, pula o step e o pipeline segue normal (gera post por curiosidade). Nenhuma execucao falha por isso. Feature flag `AppConfiguration:Comments:Enabled` default **false**.
- **Conferir a permissao no token:** apos regenerar, confirme no campo `permissions` da resposta de `refresh_access_token` (Step 10) que `instagram_business_manage_comments` esta presente.

### Runbook — ativar comentarios

1. Painel Meta → app → **Casos de uso** → "Gerenciar mensagens e conteudo no Instagram" → **Personalizar**.
2. Adicionar `instagram_business_manage_comments` (ou gerar o token de novo pelo "Generate access token" — o painel novo concede basic + content_publish + manage_comments).
3. `GET .../refresh_access_token?grant_type=ig_refresh_token&access_token=<novo>` → conferir `instagram_business_manage_comments` no campo `permissions`.
4. Testar a leitura com o token novo: `GET .../<MEDIA_ID>/comments?fields=id,text,timestamp,from{username}&limit=5&access_token=<novo>` (o `refresh_access_token` do passo 3 so funciona depois de 24 h de vida do token; erro 10/190/3 aqui = token sem a permissao).
5. Atualizar o **GitHub Secret** `META_ACCESS_TOKEN` com o token novo. O deploy reescreve o `.env` da VPS a partir dos secrets; editar o `.env` direto na VPS e sobrescrito no proximo deploy.
6. Criar a **GitHub Variable** `COMMENTS_ENABLED=true` (o `deploy.yml` a grava no `.env`) e rodar o workflow de deploy.
7. Validar: log esperado `CommentSuggestionStep: fetched N comments across M medias`.

> A resposta de exemplo de `refresh_access_token` no Step 10 ja lista `instagram_business_manage_comments` como referencia do formato — mas o token gerado com basic + content_publish nao o inclui ate ser regenerado com o escopo acima.

---

## 14. Versionamento da API

A Meta usa versionamento semantico para a Graph API. A versao atual (setembro/2026) e a **v26.0**.

**Como verificar a versao mais recente:**
- Acesse https://developers.facebook.com/docs/graph-api/changelog
- Ou consulte o dropdown de versao no Graph API Explorer

**Por que importa?** Versoes antigas da API expiram apos um periodo. Usar uma versao expirada causa erros 400. Sempre use a versao mais recente disponivel.

**Dominios corretos:**

| Tipo de endpoint | Dominio |
|------------------|---------|
| Token, refresh, debug, /me | `graph.instagram.com` |
| Midia, publicacao, insights | `graph.instagram.com/v26.0` |

---

## 15. Renovacao automatica (implementada no Worker)

A cada execucao do pipeline, antes de gerar ou publicar qualquer coisa, o Worker verifica o token e, quando necessario, chama:

```text
GET https://graph.instagram.com/refresh_access_token
  ?grant_type=ig_refresh_token
  &access_token=<TOKEN_LONGO_ATUAL>
```

Resposta:

```json
{
  "access_token": "<NOVO_TOKEN_LONGO>",
  "token_type": "bearer",
  "expires_in": 5183944
}
```

O Worker criptografa o novo token com AES-256-GCM, grava em `SystemSettings` (`META_ACCESS_TOKEN` e `META_TOKEN_EXPIRES_AT`) e passa a usar o token gravado em todas as chamadas da Meta.

**Como funciona:**

- O token de `META_ACCESS_TOKEN` (variavel de ambiente) e o ponto de partida. A validade dele e desconhecida, entao o Worker tenta renovar a cada execucao ate a Meta aceitar. A Meta so aceita tokens com mais de 24 horas.
- Depois da primeira renovacao a validade e conhecida, e o Worker so renova quando faltam menos de 14 dias.
- Se a renovacao falhar, o pipeline segue com o token atual e o motivo aparece no log: `Meta token refresh failed` (tente de novo depois de 24 horas) ou `Meta token is expired or invalid` (token expirado, ver secao 16).
- `TOKEN_ENCRYPTION_KEY` aceita exatamente 32 caracteres ou um Base64 que decodifica para 32 bytes. Nao troque depois do primeiro token gravado: o token guardado deixa de ser legivel e o Worker volta a usar `META_ACCESS_TOKEN`.

**Regras oficiais:**

- O token precisa ter mais de 24 horas para ser renovavel.
- O token nao pode estar expirado.
- Renovacoes bem-sucedidas adicionam mais 60 dias.
- Se revogado (por senha, logout ou revogacao manual), exige novo fluxo OAuth.

---

## 16. Reautorizacao manual (quando a renovacao automatica falha)

Um token expirado nao pode ser renovado. E preciso gerar outro.

1. Repita os passos 9 e 10 para gerar um novo token.
2. Atualize o secret `META_ACCESS_TOKEN` no GitHub com o novo valor.
3. Execute o deploy novamente para injetar a variavel.
4. Na proxima execucao o Worker percebe que `META_ACCESS_TOKEN` mudou, descarta o token guardado e passa a usar o novo. A renovacao automatica comeca quando o novo token completar 24 horas.

Posts que falharam na publicacao enquanto o token estava invalido sao republicados automaticamente, um por execucao (ADR-012).

---
## 17. Troubleshooting

| Sintoma | Causa provavel | Solucao |
|---|---|---|
| `OAuthException 190` | Token expirado ou invalido | Reautorizar via fluxo OAuth |
| `OAuthException 100` - "Error validating client secret" | `META_APP_SECRET` incorreto ou mal copiado | Verificar no painel do Meta: Configuracoes > Basico > Chave Secreta. Copiar sem espacos. |
| `OAuthException 100` | Permissao nao concedida | Revisar escopos e App Review |
| `OAuthException 10` | App nao tem permissao para a conta | Verificar vinculo Instagram x Pagina |
| `OAuthException 452` - "Session key invalid" | Token expirou ou formato incompativel | Gerar novo token no painel e usar `refresh_access_token` imediatamente |
| `IGApiException 10` - "Application does not have permission" no `debug_token` | Comportamento esperado para apps em desenvolvimento | Ignorar. Usar `refresh_access_token` para verificar validade do token. |
| Imagem nao aparece | URL publica nao acessivel | Verificar HTTPS e URL pre-assinada |
| `media_publish` retorna `IN_PROGRESS` | Processamento assincrono | Polling ate virar `PUBLISHED` ou `ERROR` |
| Token refresh retorna 400 | Token ainda muito novo (<24h) | Aguardar 24h ou usar novo token |
| Convite de tester nao aparece | Tentando aceitar no app do celular | Usar navegador do PC em instagram.com > Configuracoes > Permissoes do site > Apps e websites > Convites do Testador |
| Dropdown de permissoes vazio no Graph API Explorer | Token nao gerado ainda | Gerar token primeiro antes de adicionar permissoes |
| App "nao disponivel" ao gerar token | App sem permissoes configuradas | Usar fluxo "Casos de uso > Personalizar" em vez do Graph API Explorer |
| Erro ao trocar token via `ig_exchange_token` | Token do painel incompativel com endpoint OAuth | Usar `refresh_access_token` em vez de `access_token` para tokens do painel |
| Token gerado expira em 1 hora | Token de curta duracao | Usar `refresh_access_token` para obter token de 60 dias |

---

## 18. Referencias oficiais

- https://developers.facebook.com/docs/instagram-platform
- https://developers.facebook.com/docs/instagram-platform/reference/access_token
- https://developers.facebook.com/docs/instagram-platform/reference/refresh_access_token
- https://developers.facebook.com/docs/instagram-api/reference/media
- https://developers.facebook.com/docs/instagram-api/reference/media-publish
- https://developers.facebook.com/documentation/instagram-platform/create-an-instagram-app
- https://developers.facebook.com/docs/graph-api/changelog
