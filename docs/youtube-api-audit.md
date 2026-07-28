# Preparação para auditoria da YouTube Data API

## Objetivo da aplicação

O AI Video Factory é uma ferramenta privada do proprietário do canal. Ela
auxilia a criação de vídeos educativos — roteiro, narração, cenas, mídia,
edição, thumbnail e metadados — e publica o resultado nos canais administrados
pelo próprio proprietário.

A aplicação não é um SaaS, não possui cadastro público e não permite que
terceiros conectem ou publiquem em seus canais. A área operacional exige a
credencial administrativa configurada no ambiente.

## Área pública

As páginas usadas na apresentação e na auditoria não exigem login:

| Página | Rota |
| --- | --- |
| Apresentação institucional | `/` |
| Política de Privacidade | `/privacidade` |
| Termos de Uso | `/termos` |
| Suporte e contato | `/suporte` |
| Login administrativo | `/login` |
| Sitemap público | `/sitemap.xml` |
| Regras de indexação | `/robots.txt` |

O domínio definitivo é configurado em `PublicSite__PublicDomain`. Antes de
submeter a auditoria, ele deve usar HTTPS e as páginas precisam estar
publicamente acessíveis nesse domínio.

## Fluxo de autenticação Google

1. O administrador autenticado abre a conexão do YouTube por
   `GET /youtube/oauth/connect`.
2. A aplicação cria um `state` protegido e com expiração de dez minutos, além
   de um nonce em cookie `HttpOnly`.
3. O navegador é redirecionado ao consentimento OAuth 2.0 do Google.
4. O Google retorna para o URI configurado em `YouTube__RedirectUri`, que deve
   terminar em `/youtube/oauth/callback`.
5. A aplicação valida `state`, validade e nonce antes de trocar o código de
   autorização por tokens.
6. Access token e refresh token são protegidos com ASP.NET Core Data Protection
   antes de serem persistidos. Web e worker compartilham o key ring em
   `data/keys`.
7. O canal autorizado é consultado e exibido na área privada para deixar claro
   qual conta receberá a publicação.

O callback é público porque recebe o redirecionamento do Google; a validação
criptográfica de `state` e nonce impede iniciar uma sessão OAuth arbitrária.

## Escopos OAuth

| Escopo | Motivo |
| --- | --- |
| `https://www.googleapis.com/auth/youtube.upload` | Enviar vídeos e definir thumbnails. |
| `https://www.googleapis.com/auth/youtube.readonly` | Identificar e exibir o canal próprio conectado. |
| `https://www.googleapis.com/auth/youtube.force-ssl` | Ler comentários do próprio canal quando a automação de Shorts estiver habilitada. |

A ausência do escopo de comentários não bloqueia uploads. O administrador pode
revogar a autorização em
[Permissões da Conta Google](https://myaccount.google.com/permissions).

## Operações da YouTube Data API

| Operação | Uso na aplicação |
| --- | --- |
| `channels.list` com `mine=true` | Identificar o canal autenticado e obter dados básicos para a interface. |
| `commentThreads.list` | Importar comentários públicos do canal próprio para o fluxo opcional de Shorts. |
| `videos.insert` com upload retomável | Enviar o MP4 e seus metadados, visibilidade e indicação de conteúdo sintético. |
| `thumbnails.set` | Aplicar a thumbnail aprovada ao vídeo já enviado. |

O upload envia título, descrição, categoria, visibilidade e
`containsSyntheticMedia`. Hashtags são incluídas na descrição editorial. A
thumbnail é enviada separadamente. Se apenas a thumbnail falhar, a aplicação
preserva o ID do vídeo e permite tentar novamente sem reenviar o MP4.

## Fluxo de upload

1. O administrador revisa o roteiro, as cenas, o áudio, os visuais, o título e
   a thumbnail.
2. O worker renderiza o arquivo final.
3. A ação de publicação cria um job persistido; a requisição web não mantém uma
   chamada longa aberta.
4. O worker obtém um access token válido, renovando-o quando necessário.
5. A aplicação inicia `videos.insert` retomável, transfere o MP4 e persiste o
   ID retornado.
6. A aplicação chama `thumbnails.set`.
7. O estado e eventuais erros acionáveis voltam à interface privada.

O padrão atual é publicação `public` com declaração de conteúdo sintético. O
projeto Google pode impor restrições próprias enquanto não estiver auditado.

## Volume estimado

A automação foi planejada para no máximo seis uploads por dia. Os uploads são
feitos exclusivamente em canais próprios, conectados e administrados pelo
proprietário da aplicação. A leitura de comentários é paginada e limitada pela
configuração `Shorts__MaxCommentPagesPerImport`.

## Configuração do ambiente

Copie `.env.example` para `.env` e preencha, sem versionar o arquivo:

```text
PublicSite__ProjectName=AI Video Factory
PublicSite__PublicDomain=https://SEU-DOMINIO.example
PublicSite__ResponsibleName=NOME REAL DO RESPONSÁVEL
PublicSite__SupportEmail=EMAIL REAL DE SUPORTE
PublicSite__PostalAddress=ENDEREÇO APLICÁVEL

AdminAuth__Username=USUÁRIO ADMINISTRATIVO
AdminAuth__PasswordHash=HASH PBKDF2 GERADO
AdminAuth__RequireSecureCookie=true

YouTube__ClientId=CLIENT ID DO OAUTH
YouTube__ClientSecret=CLIENT SECRET DO OAUTH
YouTube__RedirectUri=https://SEU-DOMINIO.example/youtube/oauth/callback
```

Gere o hash sem imprimir a senha digitada:

```powershell
dotnet run --project tools/AdminPasswordHash
```

Copie somente o hash produzido para `AdminAuth__PasswordHash`. Nunca coloque a
senha em texto puro no `.env`, no repositório, em logs ou neste documento.

No Google Cloud Console, o URI de redirecionamento autorizado precisa ser
idêntico a `YouTube__RedirectUri`. Configure também a página inicial, política
de privacidade e termos com as URLs públicas definitivas.

## Execução local

Para localhost HTTP, use temporariamente
`AdminAuth__RequireSecureCookie=false`. Em produção HTTPS, use `true`.

```powershell
docker compose up -d --build
docker compose ps
```

Acesse:

- público: `http://localhost:8080/`;
- login: `http://localhost:8080/login`;
- área privada após login: `http://localhost:8080/app`.

Arquivos de mídia em `/media`, APIs, SSE, páginas de projeto e ações internas
também exigem o cookie administrativo.

## Capturas recomendadas para a auditoria

Não exponha IDs secretos, tokens, chaves, cookies ou valores do `.env`.

1. Página inicial pública mostrando finalidade privada, IA e uso do YouTube.
2. Política de Privacidade, incluindo as seções da YouTube Data API, retenção,
   exclusão e revogação.
3. Termos de Uso.
4. Página de suporte com contato real.
5. Tela de login.
6. Tela de consentimento OAuth do Google exibindo o nome correto da aplicação
   e os escopos solicitados.
7. Área privada mostrando o canal conectado.
8. Projeto pronto com a ação de publicar no YouTube.
9. Estado concluído com o link do vídeo publicado.
10. Opcionalmente, painel de Shorts mostrando que a importação é do próprio
    canal e que o limite é de até seis vídeos por dia.

## Checklist antes da submissão

- substituir todos os valores iniciados por `PREENCHER` ou `SEU-DOMINIO`;
- usar domínio público com HTTPS válido;
- manter `AdminAuth__RequireSecureCookie=true`;
- confirmar que `/`, `/privacidade`, `/termos` e `/suporte` abrem sem login;
- confirmar que `/app`, `/projects`, `/api` e `/media` redirecionam ao login;
- validar os links oficiais do Google e do YouTube;
- conferir domínio, tela de consentimento, marca e URI OAuth no Google Cloud;
- conectar somente a conta proprietária do canal;
- testar upload e aplicação de thumbnail;
- verificar que os logs não contêm tokens, senha ou client secret;
- capturar as telas sem informações secretas.

## Valores que ainda precisam ser fornecidos

O repositório contém somente placeholders. Antes da auditoria, o operador deve
informar o domínio HTTPS, nome e endereço aplicáveis do responsável, e-mail de
suporte, usuário e hash administrativo, Client ID e Client Secret do OAuth.
