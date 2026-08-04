# Instruções para agentes

Este arquivo vale para todo o repositório. Ele registra como trabalhar no AI
Video Factory sem desfazer decisões já tomadas.

## Antes de alterar o código

1. Leia `ARCHITECTURE.md`, `DECISIONS.md`, `ROADMAP.md` e a seção relevante do
   `README.md`.
2. Inspecione `git status` e `git diff`. O repositório pode conter trabalho do
   usuário ainda não commitado; preserve alterações não relacionadas.
3. Confirme o comportamento atual no código e nos testes. O README pode ficar
   temporariamente defasado, enquanto migrations, configurações e código
   executável representam o estado implementado.
4. Não transforme possibilidades listadas em `ROADMAP.md` em requisitos sem
   uma decisão explícita do usuário.

## Visão rápida

- Plataforma: .NET 9, C# com nullable habilitado e warnings como erros.
- Persistência: PostgreSQL 16 com pgvector e Entity Framework Core 9.
- Interface: Razor Pages, Minimal APIs, HTMX, JavaScript e CSS próprios.
- Processamento: worker separado, fila persistida em `ProjectJobs` e FFmpeg.
- Execução local de referência: Docker Compose com `db`, `web` e `worker`.
- Testes: xUnit; a suíte de mídia deve rodar no contêiner que contém FFmpeg.

## Limites entre projetos

- `domain/`: entidades, enums, requests, resultados e interfaces compartilhadas.
- `infrastructure/`: implementações, configuração, banco, providers, pipeline,
  storage, FFmpeg, custos, personagens e automação de Shorts.
- `web/`: Razor Pages, endpoints HTTP, view models, HTMX, CSS e JavaScript.
- `workers/`: consumo de jobs, retry e recuperação de tarefas abandonadas.
- `tests/`: testes unitários e de integração local, sempre sem APIs pagas.
- `assets/`: fontes e músicas distribuídas com o worker.

Mantenha `infrastructure/` organizado por tema. Novas classes não devem voltar
a ficar soltas na raiz do projeto quando pertencem claramente a
`Configuration`, `Costs`, `DB`, `Media`, `Pipeline`, `Providers`, `Shorts`,
`Storage` ou outro tema existente.

## Invariantes de arquitetura

### Pipeline e jobs

- Requisições HTTP longas apenas enfileiram trabalho. Chamadas externas,
  geração de mídia e FFmpeg são executados pelo worker.
- O estado durável fica no PostgreSQL. Não substitua a fila persistida por
  estado somente em memória.
- Jobs transitórios usam tentativas limitadas e backoff. Falhas permanentes
  precisam produzir mensagem útil ao usuário.
- Uma nova tentativa do mesmo `GenerateDraft` deve retomar o checkpoint
  persistido. Não repita roteiro, cenas, thumbnail, áudio ou visual pago que
  já possua arquivo local válido.
- A recuperação de jobs abandonados deve preservar assets válidos e restaurar
  uma cena pronta ou em revisão quando possível.
- Renderização só pode ser liberada quando não houver jobs ativos e todas as
  cenas tiverem áudio, legenda e visual válidos.

### Cenas e duração

- Quantidade, duração total e limites por cena são configuráveis e precisam
  formar uma combinação matematicamente possível.
- Em Shorts, sugestões da IA são limitadas automaticamente à capacidade das
  cenas. Com seis cenas de 5–9 s, a duração aceita é 30–54 s.
- Em `LongForm`, não imponha duração ou quantidade de palavras ao roteiro. A
  resposta do modelo define o plano, e a contagem de palavras precisa resultar
  em uma quantidade matematicamente válida de cenas dentro do perfil
  configurado.
- A duração real da narração passa a ser a duração efetiva da cena.
- Quando o áudio excede o visual além da tolerância atual, a cena entra em
  `NeedsReview`; a interface deve explicar como revisar e salvar a cena.
- Alterar narração invalida áudio, alinhamento e legenda. Alterar somente o
  prompt visual invalida somente o visual.

### Providers

- Providers são selecionados por configuração e implementam interfaces do
  domínio. Adicione integrações por trás dessas interfaces.
- Preserve os providers Fake. Eles são parte do desenvolvimento offline e dos
  testes.
- O padrão visual atual é mídia real de banco de mídia, não geração por IA:
  Pexels primeiro e Pixabay como fallback.
- Vídeos longos também mantêm StockMedia prioritário. O alvo configurável é
  aproximadamente 75%; IA, diagramas e títulos ficam para trechos em que mídia
  real não represente o conteúdo com fidelidade.
- Google Veo e Vidu Q2 permanecem disponíveis e configuráveis para uso futuro.
  Não os remova ao alterar o provider padrão.
- Separe `stock_video` de `ai_video`: stock busca vídeo real diretamente;
  vídeo IA usa sua própria seção `AiVideoGeneration`, obtém primeiro uma
  imagem-base pelo provider de imagem e envia essa imagem mais o prompt da cena
  ao provider image-to-video. Não faça fallback silencioso de `ai_video` para
  stock video quando a configuração de IA estiver ausente ou falhar.
- `AiVideoGeneration:MaxVideosPerProject` limita todas as novas animações por
  IA do projeto; o padrão atual é dois. O prompt e o pipeline devem aplicar o
  teto mesmo quando o provider retornar mais cenas `ai_video`.
- Fotografias/ilustrações que excederem o teto, ou que forem planejadas com
  vídeo IA desabilitado, usam `stock_video` de Pexels/Pixabay em vez de
  `ai_image`. Preserve `diagram`/`title` estáticos.
- Em cenas `stock_video`, preserve vídeos reais como primeira escolha. Quando
  todos os providers retornarem apenas uma imagem, o fallback configurável pode
  animá-la com Vidu Q2 somente se ainda houver orçamento de vídeo IA. Ausência
  de chave, orçamento, duração acima do limite ou falha conserva a imagem
  estática. Preserve `diagram` e `title` estáticos para legibilidade.
- Em `StockMedia:Mode=Real`, não mascare erro com `fake-image`. Fallback Fake só
  pertence ao modo explicitamente Fake.
- Ao regenerar stock media, exclua o asset visual atual. Para vídeos, descarte
  candidatos menores que o áudio além da tolerância do render, priorize a
  duração mais próxima e só então use o próximo provider ou imagem.
- Mídia externa deve ser baixada, validada e armazenada localmente. Preserve
  autor, licença, página de origem, consulta e identificador em
  `source.json`/`SourceMetadataJson`.
- Um MP4 criado pelo Vidu a partir de stock image deve manter no manifesto a
  proveniência da imagem original e excluir essa identidade em regenerações
  futuras.

### Roteiro, personagem e voz

- O roteiro responde diretamente à pergunta, tem começo, desenvolvimento e
  encerramento perceptíveis, mas não imprime rótulos narrativos.
- O texto deve ser natural para fala, sem Markdown, instruções visuais ou
  informações inventadas. Respeite aproximadamente a duração nos formatos que
  a definem; em `LongForm`, a extensão útil da resposta determina a duração.
- O personagem é resolvido antes da geração e seus dados relevantes são
  copiados para o projeto, garantindo consistência histórica.
- Para ElevenLabs `eleven_v3`, não envie `previous_text` ou `next_text`; o
  provider não suporta esses campos nesse modelo. Outros modelos podem usá-los.
- Google Cloud TTS é a alternativa configurável de voz e autentica por
  Application Default Credentials. Preserve as marcas SSML para alinhamento,
  o fallback proporcional baseado na duração real do WAV e o rastreamento de
  caracteres faturáveis; não persista o JSON da conta de serviço.

### Thumbnails

- A IA gera apenas o fundo sem letras, números, logotipos ou marcas-d'água.
- Cores e elementos do fundo seguem o assunto; não imponha paleta fixa.
- Preserve área e contraste no centro para o título.
- O título definitivo é criado na mesma resposta estruturada do roteiro
  principal, persistido em `Script.Title` e reutilizado no YouTube e na
  thumbnail. Não faça uma segunda chamada de texto ao regenerar a thumbnail.
- O título deve despertar interesse sem usar clickbait enganoso.
- O texto é composto localmente com ImageSharp, centralizado, em no máximo
  quatro linhas, com tamanho automático, margens, contorno, sombra, destaques
  e preservação de acentos e pontuação.
- A fonte display é configurável por `.ttf`/`.otf`; o padrão é Bebas Neue.
- YouTube usa 1280×720. A capa para Instagram é independente e termina em
  1080×1350.

### Renderização

- FFmpeg aplica a narração por cena, transições, movimento suave em imagens e
  música de fundo.
- O SRT continua sendo gerado, mas legendas sobrepostas no vídeo são opcionais
  por projeto e ficam desativadas por padrão, inclusive em Shorts.
- O padrão é fade de 0,25 s, zoom suave e playlist alternada das duas músicas
  lo-fi em `assets/music`.
- Todo `YouTubeShort` recebe antes das cenas a vinheta de dois segundos em
  `assets/video/shorts`, com “Inaê Responde” composto pelo FFmpeg usando a
  mesma fonte configurada para thumbnails. Vídeos padrão não recebem a vinheta.
- A trilha deve permanecer abaixo da voz; volume padrão 12% com ducking.
- Preserve o fallback ambiente sintético caso a playlist não esteja disponível.

### YouTube

- Tokens OAuth nunca ficam em texto puro. Use Data Protection com chaves
  persistidas fora da pasta pública.
- Trate permissões separadamente:
  - `youtube.upload`: envio de vídeos;
  - `youtube.readonly`: identificação do canal conectado;
  - `youtube.force-ssl`: leitura de comentários.
- A ausência de permissão de comentários nunca deve bloquear upload.
- Exiba visualmente canal, avatar e necessidade de reconexão quando disponíveis.
- Retry de upload reutiliza o MP4 renderizado. Se o vídeo já recebeu um ID e
  apenas a thumbnail falhou, reutilize esse ID para evitar novo upload.
- A privacidade padrão é `public` e o upload declara
  `status.containsSyntheticMedia=true`.
- Descrição curta e hashtags nascem na mesma resposta estruturada do roteiro.
  A descrição final nunca copia o roteiro inteiro e termina com o CTA fixo de
  `#InaêResponde`.

### Shorts e pgvector

- Comentários só são elegíveis quando contêm `Shorts:RequiredHashtag`, por
  padrão `#InaêResponde`. Preserve o comentário original, mas remova a hashtag
  de perguntas, embeddings, agrupamentos e prompts.
- A comparação da hashtag ignora caixa e acentos, aceitando também
  `#inaeresponde`.
- Rejeite antes do embedding perguntas que dependam do contexto do vídeo e não
  informem o assunto explicitamente. Não bloqueie perguntas autossuficientes
  apenas porque começam com “Será que”.
- A busca de similaridade no PostgreSQL deve ordenar diretamente por
  `CosineDistance` antes de projetar DTOs; preserve uma forma que o provider
  Npgsql consiga traduzir para o operador pgvector `<=>`.
- Mensagens gravadas em `Comments.RejectionReason` não podem ultrapassar os
  500 caracteres definidos no modelo. Uma falha de análise não deve derrubar
  o restante do ciclo.

### Fila editorial

- O cadastro em lote apenas persiste perguntas; normalização, embedding,
  geração, render e publicação pertencem ao worker.
- Preserve `Question.TargetKind` e `GeneratedVideo.Kind` até criar o projeto:
  `YouTubeShort`, `Standard` e `LongForm` usam seus próprios perfis.
- Perguntas editoriais repetidas não podem entrar em produção. Compare texto
  normalizado com perguntas e projetos e use embeddings para a barreira
  semântica entre pipelines.
- `EditorialQueue:MaxPublicationsPerDay` limita reservas e uploads automáticos
  por dia UTC. Não conte a fila editorial no limite separado dos Shorts.
- A automação inicia desativada. Publicação ainda exige `AutoPublish`, conexão
  OAuth válida e permissão `youtube.upload`.

### Custos

- Toda chamada potencialmente paga deve criar um `VideoApiUsage` antes do
  envio e concluí-lo, falhá-lo ou cancelá-lo ao final.
- Preço desconhecido não é custo zero. Use `ApiCostStatus.Unknown`.
- Preços públicos são versionados por vigência em `ApiPrices`; não altere
  retroativamente uma versão já utilizada.
- Não persista chaves, prompts completos, respostas completas ou mídia Base64
  no rastreamento. `RawUsageJson` contém somente metadados de uso necessários.

### Frontend HTMX

- O workspace recebe eventos SSE e usa HTMX somente para buscar e substituir a
  partial atualizada. Preserve a posição horizontal da timeline nos swaps,
  inclusive quando o usuário está no final da lista.
- Mudanças do worker chegam ao web por `LISTEN/NOTIFY` do PostgreSQL. Não
  reintroduza polling no navegador nem dependa de memória compartilhada entre
  os processos.
- Formulários de edição devem permanecer contidos no card e utilizáveis em
  telas menores.
- A exclusão de projeto exige confirmação explícita.
- Erros de ações assíncronas devem chegar ao usuário com mensagem acionável.

### Acesso público e autenticação

- A área institucional (`/`, `/privacidade`, `/termos` e `/suporte`) é pública.
  `/login` também é anônimo, mas deve usar `noindex`.
- A operação começa em `/app`. Razor Pages internas, Minimal APIs, SSE,
  conexão OAuth iniciada pelo administrador e mídia em `/media` exigem Cookie
  Authentication.
- O callback `/youtube/oauth/callback` permanece anônimo porque recebe o
  redirecionamento do Google; preserve validação de `state`, validade e nonce.
- Existe somente um administrador externo. Não adicione Identity, cadastro,
  recuperação de senha ou tabela de usuários sem nova decisão.
- Nunca persista senha administrativa em texto puro. Use o hash PBKDF2
  configurado em `AdminAuth:PasswordHash`.
- Requisições mutáveis exigem antiforgery. Ações HTMX enviam o token pelo
  header `X-CSRF-TOKEN`.
- Em produção, cookies administrativos e antiforgery usam `Secure`; a exceção
  `RequireSecureCookie=false` é somente para localhost HTTP.
- Sitemap contém somente páginas institucionais. Rotas internas e login devem
  permanecer fora de indexação.

## Configuração e segredos

- Nunca versione `.env`, chaves de API, tokens OAuth ou JSON de service account.
- Use Options e variáveis com `__` para configuração hierárquica.
- Web e worker precisam compartilhar banco, storage e valores de planejamento
  compatíveis.
- Valide somente o provider ativo; uma chave de provider inativo não deve ser
  obrigatória.

## Banco e migrations

- Mudanças de schema exigem migration EF Core e atualização do model snapshot.
- Migrations devem preservar dados existentes. Não use `EnsureCreated` como
  substituto.
- Gere migrations com:

```powershell
dotnet tool restore
dotnet tool run dotnet-ef migrations add NomeDaMigration `
  --project infrastructure/VideoMaker.Infrastructure.csproj `
  --startup-project web/VideoMaker.Web.csproj `
  --output-dir DB/Migrations
```

- Aplique com:

```powershell
dotnet tool run dotnet-ef database update `
  --project infrastructure/VideoMaker.Infrastructure.csproj `
  --startup-project web/VideoMaker.Web.csproj
```

## Verificação obrigatória

Para alterações comuns:

```powershell
dotnet restore VideoMaker.slnx
dotnet build VideoMaker.slnx -c Release --no-restore
dotnet test tests/VideoMaker.Tests.csproj --no-restore
git diff --check
```

Os testes que geram mídia precisam de FFmpeg. A validação reproduzível completa
é:

```powershell
docker build -f tests/Dockerfile -t videomaker-tests .
docker run --rm videomaker-tests
```

Testes automatizados não podem chamar OpenAI, ElevenLabs, Google, Vidu, Pexels,
Pixabay ou YouTube reais. Use handlers controlados, banco em memória e Fakes.

Ao alterar contêineres ou comportamento de runtime:

```powershell
docker compose up -d --build web worker
docker compose ps
docker compose logs --since 2m web worker
```

## Documentação

- Atualize `ARCHITECTURE.md` quando mudar componentes, dependências ou fluxos.
- Registre decisões duráveis em `DECISIONS.md`.
- Atualize `ROADMAP.md` apenas para itens explicitamente decididos ou pontos
  realmente em aberto.
- Atualize `CONTRIBUTING.md` quando mudar o fluxo de desenvolvimento.
- Atualize o `README.md` quando mudar configuração ou uso pelo operador.

## Pontos em aberto

Os pontos ainda não decididos ficam centralizados em `ROADMAP.md`. Não escolha
por conta própria provider futuro, hospedagem, autenticação multiusuário, storage em
nuvem, política de publicação pública ou novas redes sociais.
