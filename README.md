# AI Video Factory

Sistema web que transforma uma pergunta em um projeto editável de vídeo
educativo por cenas. O pipeline gera roteiro estruturado, plano de cenas,
narração, alinhamento, legendas, mídia visual e MP4 final.

Texto, voz e vídeo podem usar provedores Fake ou reais de forma independente:

- texto: Fake ou OpenAI Responses API;
- voz: Fake, ElevenLabs ou Google Cloud TTS com alinhamento;
- vídeo: Fake ou Google Veo 3.1;
- imagem: Fake nesta etapa.

Nenhuma API paga é obrigatória. A configuração padrão é totalmente Fake.

## Início rápido — totalmente Fake

Pré-requisito: Docker Desktop.

```powershell
docker compose up --build
```

Abra [http://localhost:8080](http://localhost:8080). O PostgreSQL, o site e o
worker sobem juntos; o worker já contém FFmpeg. O schema e as migrations são
aplicados automaticamente.

Para encerrar mantendo projetos e mídias:

```powershell
docker compose down
```

Para também remover todos os dados dos volumes:

```powershell
docker compose down -v
```

A configuração Fake equivalente é:

```json
{
  "AiProviders": {
    "Text": { "Provider": "Fake" },
    "Speech": { "Provider": "Fake" },
    "Video": { "Provider": "Fake" },
    "Image": { "Provider": "Fake" }
  }
}
```

Os Fakes geram WAV e MP4 válidos, além de PNG, SRT e alinhamento JSON. O atraso
simulado é configurado por `AiProviders__Fake__DelayMilliseconds`.

## Acesso administrativo e área pública

As rotas `/`, `/privacidade`, `/termos` e `/suporte` são públicas. Toda a
operação existente fica em `/app` e exige Cookie Authentication, inclusive
APIs, SSE e arquivos gerados em `/media`. A raiz exibida após subir o Compose
é a apresentação institucional; acesse `/login` para entrar na operação.

Existe somente um administrador, configurado externamente. Gere o hash PBKDF2
da senha:

```powershell
dotnet run --project tools/AdminPasswordHash
```

Preencha no `.env`:

```text
PublicSite__ProjectName=AI Video Factory
PublicSite__PublicDomain=http://localhost:8080
PublicSite__ResponsibleName=PREENCHER
PublicSite__SupportEmail=PREENCHER
PublicSite__PostalAddress=PREENCHER
AdminAuth__Username=admin
AdminAuth__PasswordHash=pbkdf2-sha256$...
AdminAuth__RequireSecureCookie=false
```

`RequireSecureCookie=false` é permitido somente no localhost HTTP. No domínio
de produção com HTTPS, defina `AdminAuth__RequireSecureCookie=true`. A senha
em texto puro nunca é salva; somente o hash vai para a configuração.

As configurações públicas e o roteiro para a auditoria OAuth estão em
[`docs/youtube-api-audit.md`](docs/youtube-api-audit.md).

## Quantidade e duração das cenas

O planejamento é configurado na seção `SceneGeneration`, presente no
`appsettings.json` do site e do worker:

```json
{
  "SceneGeneration": {
    "DesiredProjectDurationSeconds": 60,
    "TargetSceneCount": 12,
    "MinSceneDurationSeconds": 3,
    "MaxSceneDurationSeconds": 6
  },
  "ScriptGeneration": {
    "WordsPerMinute": 165
  }
}
```

O Fake e a OpenAI geram exatamente `TargetSceneCount` cenas. As durações
planejadas são distribuídas entre os limites configurados e somam
`DesiredProjectDurationSeconds`. A combinação precisa ser possível; por
exemplo, 12 cenas de 3 a 6 segundos aceitam uma duração total entre 36 e 72
segundos. Uma configuração incoerente impede a aplicação de iniciar e informa
qual campo deve ser corrigido.

Em Docker ou `.env`, use:

```text
SceneGeneration__DesiredProjectDurationSeconds=60
SceneGeneration__TargetSceneCount=12
SceneGeneration__MinSceneDurationSeconds=3
SceneGeneration__MaxSceneDurationSeconds=6
ScriptGeneration__WordsPerMinute=165
```

Esses valores controlam o planejamento. Depois que a narração é sintetizada, a
duração real do áudio passa a ser a duração efetiva da cena para evitar cortes.
Se o Google Veo for reativado, o próprio adaptador ainda normaliza seus vídeos
para as durações aceitas pelo provedor (4, 6 ou 8 segundos).

### Vídeos longos

Na página `/app`, o operador pode escolher entre **Vídeo rápido** e
**Vídeo longo**. O modo longo não envia uma duração nem uma quantidade de
palavras ao modelo: a extensão útil do roteiro retornado define a duração
estimada e a quantidade de cenas. Não existe um teto de duração imposto pelo
planejador da aplicação; permanecem apenas os limites técnicos do provider e
do modelo.

O perfil longo usa `gpt-5.6-sol` somente para roteiro e planejamento de cenas,
sem alterar o modelo dos vídeos rápidos ou dos Shorts. As cenas são planejadas
entre 8 e 12 segundos, com alvo de 10 segundos. O prompt visual prioriza
`stock_video` em aproximadamente 75% do projeto e reserva IA, diagramas ou
títulos para trechos sem representação real adequada. `stock_video` continua
independente e busca vídeos reais; `ai_video` cria uma imagem-base coerente e a
anima com o provider configurado em `AiVideoGeneration`. Quando essa capacidade
está habilitada, o planejamento usa no máximo duas cenas `ai_video` e encaminha
as demais fotografias/ilustrações para `stock_video`. Diagramas e títulos
continuam estáticos.

```text
LongFormGeneration__Enabled=true
LongFormGeneration__TextModel=gpt-5.6-sol
LongFormGeneration__RequestTimeoutMinutes=15
LongFormGeneration__EstimatedWordsPerMinute=165
LongFormGeneration__MinSceneDurationSeconds=8
LongFormGeneration__PreferredSceneDurationSeconds=10
LongFormGeneration__MaxSceneDurationSeconds=12
LongFormGeneration__StockMediaTargetPercent=75
```

Os preços versionados de `generate_script` e `generate_scenes` para o Sol são
semeados em `ApiPrices` conforme a
[página oficial do modelo](https://developers.openai.com/api/docs/models/gpt-5.6-sol).

## Transições e movimento visual

O render final usa uma transição real entre as cenas, sem sobrepor as
narrações. O padrão é um `fade` de 0,25 segundo. Imagens estáticas recebem um
zoom suave alternado de aproximação e afastamento; a primeira cena entra com
fade-in e a última termina com fade-out.

```json
{
  "Ffmpeg": {
    "Transition": {
      "Enabled": true,
      "Type": "fade",
      "DurationSeconds": 0.25
    },
    "ImageMotion": {
      "Enabled": true,
      "ZoomPercent": 4
    }
  }
}
```

Em Docker ou `.env`:

```text
Ffmpeg__Transition__Enabled=true
Ffmpeg__Transition__Type=fade
Ffmpeg__Transition__DurationSeconds=0.25
Ffmpeg__ImageMotion__Enabled=true
Ffmpeg__ImageMotion__ZoomPercent=4
```

Também estão disponíveis `fadeblack`, `fadewhite`, `dissolve`, `smoothleft`,
`smoothright`, `smoothup` e `smoothdown`. A duração aceita vai até 2 segundos
e é automaticamente reduzida quando houver uma cena muito curta.

## Vinheta dos Shorts

Todo projeto do tipo `YouTubeShort` recebe automaticamente uma introdução
vertical de dois segundos antes da primeira cena. O arquivo-base fica em
`assets/video/shorts/intro-2s.mp4`; durante a explosão, o FFmpeg compõe
“Inaê Responde” com a mesma fonte definida em `Thumbnail:FontPath`, além do
mesmo contorno escuro usado nas thumbnails. O áudio curto da vinheta é
preservado e a narração começa depois dela.

Vídeos padrão não recebem essa introdução. Os dois segundos são acrescentados
somente ao MP4 final e não entram no cálculo das seis cenas do Short.

```text
Ffmpeg__ShortsIntro__Enabled=true
Ffmpeg__ShortsIntro__FilePath=video/shorts/intro-2s.mp4
Ffmpeg__ShortsIntro__Text=Inaê Responde
Ffmpeg__ShortsIntro__DurationSeconds=2
Ffmpeg__ShortsIntro__TextStartSeconds=0.1
Ffmpeg__ShortsIntro__TextFadeInSeconds=0.3
Ffmpeg__ShortsIntro__TextFadeOutSeconds=0.25
Ffmpeg__ShortsIntro__AudioVolume=0.8
```

Para desativá-la temporariamente, use
`Ffmpeg__ShortsIntro__Enabled=false`. O MP4 e a fonte são empacotados na
publicação do worker.

## Música de fundo

O render usa por padrão uma playlist local com duas faixas lo-fi do Pixabay.
Cada nova renderização escolhe a próxima faixa em rodízio. A música é repetida
quando necessário, cortada no final do vídeo e recebe fade de entrada e saída.
O volume fica em 12% e o `ducking` reduz automaticamente a trilha durante a
narração.

```json
{
  "Ffmpeg": {
    "BackgroundMusic": {
      "Enabled": true,
      "Source": "Playlist",
      "FilePath": "",
      "Playlist": [
        "music/leberch-lo-fi-chill-524418.mp3",
        "music/leberch-calm-lo-fi-524696.mp3"
      ],
      "Volume": 0.12,
      "DuckingEnabled": true
    }
  }
}
```

As faixas ficam em `assets/music` no repositório e são empacotadas em
`music/` na publicação do worker. Se nenhuma delas estiver disponível, o
renderizador usa automaticamente a trilha ambiente sintética como fallback.

Para usar um MP3, WAV ou outro áudio próprio, coloque o arquivo dentro do
`AssetStorage:RootPath` e configure um caminho relativo:

```text
Ffmpeg__BackgroundMusic__Source=File
Ffmpeg__BackgroundMusic__FilePath=music/minha-trilha.mp3
```

O arquivo é repetido quando for menor que o vídeo e cortado exatamente no final.
Para voltar à trilha sintética, use
`Ffmpeg__BackgroundMusic__Source=GeneratedAmbient`.
Para desativar a música, use
`Ffmpeg__BackgroundMusic__Enabled=false`.

## Thumbnails

O fluxo completo gera uma thumbnail 1280×720 depois do roteiro e das cenas:

1. a mesma resposta estruturada do roteiro cria o título definitivo e o salva
   em `Script.Title`;
2. `IThumbnailBackgroundGenerationService` gera somente o fundo;
3. o serviço seleciona localmente as palavras de destaque e
   `ThumbnailComposer` redimensiona o fundo e aplica o título;
4. o PNG final e o fundo sem texto são salvos na pasta do projeto.

O provedor inicial usa a Image API da OpenAI com `gpt-image-2`. O texto é
composto com ImageSharp.Drawing em até quatro linhas, centralizado, com tamanho
automático, margens seguras, contorno, sombra e palavras destacadas.

```json
{
  "Thumbnail": {
    "Enabled": true,
    "Width": 1280,
    "Height": 720,
    "FontPath": "fonts/bebas-neue/BebasNeue-Regular.ttf",
    "SafeMarginHorizontal": 96,
    "SafeMarginVertical": 64,
    "MaxLines": 4,
    "MaxFontSize": 126,
    "MinFontSize": 48,
    "TextColor": "#FFFFFF",
    "HighlightColor": "#FFD54A",
    "OutlineColor": "#090A0F",
    "Background": {
      "Provider": "OpenAI",
      "Model": "gpt-image-2",
      "ApiKey": "",
      "Quality": "medium"
    }
  }
}
```

O título é gerado pelo provider principal, junto com o roteiro, e reutilizado
sem uma segunda chamada de texto quando a thumbnail é criada novamente.
`Thumbnail:Background:ApiKey`, quando vazia, reutiliza
`AiProviders:Text:ApiKey`. Para substituir a fonte, informe o caminho absoluto
ou relativo ao diretório publicado de qualquer `.ttf` ou `.otf`. A fonte
padrão é Bebas Neue, distribuída sob SIL Open Font License em `assets/fonts`.

Use `Thumbnail__Background__Provider=Fake` para testar o fundo sem chamadas
externas. A geração Fake do roteiro também fornece um título persistido.

Além da saída 16:9 do YouTube, a tela do projeto permite gerar sob demanda uma
capa 4:5 para o feed do Instagram. Ela reutiliza o mesmo título, provider de
fundo e compositor, mas é salva separadamente em 1080×1350 e não substitui a
thumbnail do vídeo:

```text
Thumbnail__InstagramWidth=1080
Thumbnail__InstagramHeight=1350
Thumbnail__InstagramGenerationWidth=1088
Thumbnail__InstagramGenerationHeight=1360
```

As dimensões de geração são múltiplas de 16 para a API de imagens; o compositor
faz o recorte final exato de 1080×1350.

## Publicação no YouTube com OAuth

O botão do YouTube aparece na área do projeto. O fluxo conecta uma conta Google
com OAuth de aplicação Web, guarda os tokens criptografados, renova o acesso no
worker e envia o MP4 por upload recomeçável. A thumbnail 16:9 é convertida para
JPEG abaixo de 2 MB antes de ser aplicada ao vídeo.

No Google Cloud:

1. crie ou selecione um projeto;
2. habilite a **YouTube Data API v3**;
3. configure a tela de consentimento OAuth;
4. crie um Client OAuth do tipo **Aplicativo da Web**;
5. adicione exatamente
   `http://localhost:8080/youtube/oauth/callback` aos URIs de redirecionamento
   autorizados;
6. configure o Client ID e o Client Secret somente no ambiente.

```text
YouTube__Enabled=true
YouTube__ClientId=...
YouTube__ClientSecret=...
YouTube__RedirectUri=http://localhost:8080/youtube/oauth/callback
YouTube__PrivacyStatus=public
YouTube__ContainsSyntheticMedia=true
YouTube__CategoryId=27
```

Para produção, use HTTPS e troque o Redirect URI tanto no Google Cloud quanto
na configuração da aplicação. São solicitados os escopos `youtube.upload`,
`youtube.readonly` e `youtube.force-ssl`. A visibilidade padrão é `public` e o
upload declara `status.containsSyntheticMedia=true`, exibindo ao YouTube que o
vídeo contém conteúdo sintético. Projetos da YouTube Data API criados depois de
28 de julho de 2020 e ainda não auditados pelo Google podem ter todo upload
forçado para privado mesmo quando a aplicação envia `public`.

A resposta estruturada que cria o roteiro também gera uma descrição de uma ou
duas frases e de três a cinco hashtags relacionadas ao assunto, sem uma chamada
adicional. A publicação acrescenta `#InaêResponde`, `#Shorts` quando aplicável e
termina sempre com a chamada fixa do canal. Para roteiros antigos, o gancho e o
título são usados como fallback; o texto completo do roteiro não é mais copiado
para a descrição.

Os tokens OAuth nunca são gravados em texto puro. Eles ficam protegidos no
PostgreSQL, e as chaves de proteção ficam no volume compartilhado em
`data/keys` (no Docker, `/app/data/keys`), fora da rota pública de mídia.

## Shorts automáticos a partir dos comentários

O painel `/app/shorts` importa comentários apenas do canal conectado, descarta
spam e textos sem pergunta, gera embeddings, agrupa perguntas semanticamente e
enfileira as melhores respeitando o limite diário. Cada Short usa o personagem
padrão Inaê, formato 9:16, roteiro curto com CTA, o pipeline existente de
narração/mídia/thumbnail e, quando habilitado, publicação automática.

O PostgreSQL usa `pgvector`; por isso o Compose utiliza a imagem
`pgvector/pgvector:pg16`. A troca de imagem preserva o volume atual. Depois de
atualizar esta versão, conecte novamente o YouTube uma vez para conceder também
o escopo de leitura `youtube.readonly`.

A deduplicação é executada no PostgreSQL com distância de cosseno (`<=>`), sem
carregar todos os embeddings na aplicação. Se um comentário falhar durante a
análise, o erro é limitado ao tamanho aceito pelo banco e as demais etapas do
ciclo continuam. Comentários ainda em `Imported` são retomados ao executar o
ciclo novamente.

Por padrão, somente comentários que contêm `#InaêResponde` são elegíveis. A
hashtag é preservada no comentário original para auditoria, mas removida antes
do embedding, agrupamento e geração do roteiro. Perguntas vagas que dependem do
contexto visual, como “Será que é IA?”, também são descartadas; a pergunta deve
nomear claramente o assunto. A comparação ignora maiúsculas, minúsculas e
acentos, portanto `#inaeresponde` também é aceito. O CTA dos Shorts informa a
hashtag configurada.

Configuração mínima:

```dotenv
Shorts__Enabled=false
Shorts__AutoPublish=true
Shorts__PollIntervalMinutes=15
Shorts__PipelinePollIntervalSeconds=5
Shorts__MaxVideosPerDay=6
Shorts__SimilarityThreshold=0.90
Shorts__MinimumLikes=0
Shorts__MinimumCommentLength=12
Shorts__RequiredHashtag=#InaêResponde
Shorts__DesiredDurationSeconds=45
Shorts__TargetSceneCount=6
Shorts__MinSceneDurationSeconds=5
Shorts__MaxSceneDurationSeconds=9
Shorts__BurnSubtitles=false
Shorts__TextModel=gpt-5-nano
Shorts__VoiceModel=eleven_v3
Shorts__VideoModel=stock-video
Shorts__Embedding__Provider=OpenAI
Shorts__Embedding__Model=text-embedding-3-small
Shorts__Embedding__ApiKey=
Shorts__Embedding__Dimensions=512
```

### Entrada manual de ideias

O painel `/app/content-ideas` aceita uma pergunta, assunto ou frase curta,
normaliza a entrada com resposta estruturada da IA e a compara semanticamente
com comentários, itens em fila, vídeos em geração e publicações. A origem,
personagem, prioridade, briefing, tokens, custo, tempo e usuário criador ficam
registrados em `Questions`.

Conteúdo semelhante entra em revisão e oferece as ações de adicionar mesmo
assim, substituir um item ainda não iniciado ou gerar outra abordagem. Sem
duplicidade, a ideia é aprovada para o scheduler; `Gerar agora` tenta ocupar uma
vaga imediatamente sem ultrapassar `Shorts__MaxVideosPerDay`. O pipeline de
roteiro, áudio, cenas, thumbnail, render e publicação continua sendo o mesmo
usado pelos comentários.

```text
ManualContentIdeas__Enabled=true
ManualContentIdeas__DefaultPriority=Normal
ManualContentIdeas__DuplicateSimilarityThreshold=0.90
ManualContentIdeas__AutoApprove=true
ManualContentIdeas__Provider=OpenAI
ManualContentIdeas__Model=gpt-5-nano
```

A automação inicia desativada para não consumir quota nem publicar sem revisão
da configuração. Mesmo desativada, as ações manuais do painel permitem testar
importação, análise, fila e avanço do pipeline separadamente.

### Fila editorial automática

O painel `/app/editorial-queue` cadastra lotes com uma pergunta por linha. O
formato é escolhido por lote:

- **Short:** 9:16, seis cenas e vinheta;
- **Vídeo curto:** 16:9, duração e cenas de `SceneGeneration`;
- **Vídeo longo:** 16:9, modelo e cenas de `LongFormGeneration`, com duração
  definida pela extensão útil do roteiro.

O cadastro não chama APIs. O worker normaliza e cria os embeddings, bloqueia
itens semanticamente parecidos e só então reserva a geração. A checagem cobre
perguntas de comentários, ideias manuais, itens editoriais anteriores e também
as perguntas originais dos projetos criados diretamente. A comparação com
projetos sem embedding usa texto normalizado; a comparação entre perguntas usa
embedding.

O limite é próprio da fila editorial e vale por dia UTC. Ele restringe tanto
novas reservas quanto uploads automáticos, evitando que um backlog publique
mais do que o permitido. O painel mostra limite, reservas, publicações e a conta
do YouTube que receberá os vídeos.

```text
EditorialQueue__Enabled=false
EditorialQueue__AutoPublish=true
EditorialQueue__PollIntervalMinutes=15
EditorialQueue__PipelinePollIntervalSeconds=5
EditorialQueue__MaxPublicationsPerDay=6
EditorialQueue__MaxQuestionsPerBatch=50
EditorialQueue__DefaultKind=Standard
```

`DefaultKind` aceita `YouTubeShort`, `Standard` ou `LongForm`. A fila começa
desativada para evitar chamadas pagas e publicação acidental; é possível
cadastrar perguntas antes de ativá-la.

## Configurar provedores reais

Copie `.env.example` para `.env`, preencha somente os provedores que deseja
ativar e nunca versiona esse arquivo.

### OpenAI

```text
AiProviders__Text__Provider=OpenAI
AiProviders__Text__Model=gpt-5.6
AiProviders__Text__ApiKey=...
```

O serviço usa a Responses API com JSON Schema estrito para produzir roteiro e
cenas estruturadas. O modelo é configurável.

### ElevenLabs

```text
AiProviders__Speech__Provider=ElevenLabs
AiProviders__Speech__Model=eleven_v3
AiProviders__Speech__ApiKey=...
AiProviders__Speech__VoiceId=...
AiProviders__Speech__LanguageCode=pt
AiProviders__Speech__Speed=1.08
```

A voz deve ser criada ou escolhida manualmente no ElevenLabs; informe seu
`VoiceId`. Se `eleven_v3` não estiver disponível na conta, altere apenas
`AiProviders__Speech__Model`, por exemplo para `eleven_multilingual_v2`.
`AiProviders__Speech__Speed` aceita valores de `0.7` a `1.2`; o perfil de
cadência rápida usa `1.08`, que acelera a voz sem aplicar pós-processamento no
áudio.

O sistema usa a rota HTTP com timestamps, salva um áudio por cena e grava o
alinhamento bruto em `alignment.json`. Clonagem de voz não faz parte da
interface.

Use uma voz clonada somente com autorização expressa do titular da voz.

### Google Cloud Text-to-Speech

O Google Cloud TTS pode substituir o ElevenLabs sem alterar o pipeline:

```text
AiProviders__Speech__Provider=GoogleTTS
AiProviders__Speech__Model=Neural2
AiProviders__Speech__ApiKey=
AiProviders__Speech__VoiceId=pt-BR-Neural2-A
AiProviders__Speech__LanguageCode=pt-BR
AiProviders__Speech__Speed=1.08
GOOGLE_APPLICATION_CREDENTIALS=/run/secrets/google-service-account.json
```

No Google Cloud, habilite a Cloud Text-to-Speech API, mantenha faturamento e
quota válidos e conceda acesso à identidade usada pelo worker. A autenticação
usa Application Default Credentials (ADC), a mesma estratégia documentada para
o Veo; não coloque JSON de conta de serviço em `appsettings.json` ou no
repositório. Para Docker, use o volume somente leitura mostrado na seção do
Google Veo.

`VoiceId` é o nome de voz publicado pelo Google. Para português do Brasil,
exemplos atuais incluem `pt-BR-Neural2-A`, `pt-BR-Standard-C` e vozes
`pt-BR-Chirp3-HD-*`. `LanguageCode` deve ser um locale BCP-47 completo, como
`pt-BR`. `Speed` aceita de `0.25` a `2.0`.

O adaptador solicita `LINEAR16`, salva `narration.wav` e adiciona marcas SSML
por palavra para obter os pontos de tempo. Quando a família escolhida não
devolve marcas, o alinhamento é distribuído pela duração real do WAV, mantendo
SRT e renderização disponíveis. A família de preço é derivada do nome da voz
(`Standard`, `WaveNet`, `Neural2`, `Polyglot`, `Chirp3-HD` ou `Studio`), e os
caracteres faturáveis são registrados em `VideoApiUsages`.

### Google Veo 3.1

```text
AiVideoGeneration__Enabled=true
AiVideoGeneration__Provider=GoogleVeo
AiVideoGeneration__Model=veo-3.1-generate-001
AiVideoGeneration__GoogleProjectId=meu-projeto
AiVideoGeneration__Location=us-central1
AiVideoGeneration__AspectRatio=16:9
AiVideoGeneration__Resolution=1080p
AiVideoGeneration__MaxVideosPerProject=2
```

No Google Cloud:

1. crie ou escolha um projeto;
2. habilite a Vertex AI API;
3. conceda à identidade executora as permissões necessárias para Vertex AI e,
   se for usado um URI do Cloud Storage, para ler o objeto;
4. configure Application Default Credentials (ADC).

Para execução local, uma opção de desenvolvimento é:

```powershell
gcloud auth application-default login
$env:GOOGLE_APPLICATION_CREDENTIALS="C:\caminho\adc.json"
```

Para Docker, monte a credencial como arquivo somente leitura. Crie localmente
um `docker-compose.override.yml` não versionado:

```yaml
services:
  worker:
    environment:
      GOOGLE_APPLICATION_CREDENTIALS: /run/secrets/google-service-account.json
    volumes:
      - C:/caminho/google-service-account.json:/run/secrets/google-service-account.json:ro
```

Não coloque o JSON da conta de serviço em `appsettings.json`, `.env`, logs ou
no repositório.

Quando `AiVideoGeneration__Provider=GoogleVeo`, o Veo é usado nas cenas
`ai_video`. Durações são normalizadas para 4, 6 ou 8 segundos. O worker inicia
a operação, consulta o status e baixa o MP4; o navegador apenas acompanha o
estado por SSE e atualiza a partial pelo HTMX.

### Vidu Q2

O Vidu é uma alternativa de vídeo de IA para cenas `ai_video`. A integração usa
o endpoint assíncrono oficial, consulta o `task_id` até a conclusão e salva o
MP4 imediatamente no armazenamento local:

```text
AiVideoGeneration__Enabled=true
AiVideoGeneration__Provider=ViduQ2
AiVideoGeneration__Model=viduq2
AiVideoGeneration__ImageToVideoModel=viduq2-turbo
AiVideoGeneration__ApiKey=sua-chave
AiVideoGeneration__AspectRatio=16:9
AiVideoGeneration__Resolution=720p
AiVideoGeneration__MaxVideosPerProject=2
AiVideoGeneration__PollIntervalSeconds=10
AiVideoGeneration__TimeoutMinutes=15
```

Uma cena `ai_video` não faz text-to-video direto. O worker primeiro usa
`IImageGenerationService` para obter uma imagem-base 16:9 ou 9:16 a partir do
prompt visual da cena. Em seguida envia o arquivo local como primeiro frame ao
endpoint image-to-video com `viduq2-turbo`. O prompt enviado junto da imagem
preserva sujeito, ambiente e identidade visual e solicita movimento natural e
movimento de câmera coerentes, sem texto, logos ou elementos desconectados.

O schema de planejamento acompanha a configuração: com
`AiVideoGeneration__Enabled=true`, no máximo
`AiVideoGeneration__MaxVideosPerProject` imagens fotográficas/ilustrativas são
planejadas como `ai_video`; o padrão é duas. As demais usam vídeos prontos de
Pexels/Pixabay como `stock_video`. O pipeline reaplica o limite caso o modelo
não obedeça ao prompt. Com `Enabled=false`, `ai_video` e `ai_image` são
omitidos e essas cenas também usam `stock_video`.

PNG, JPEG e WebP são enviados em Base64. A duração do Vidu é limitada a 1–10
segundos. Áudio e BGM ficam desativados porque a pipeline aplica narração e
música separadamente.

Com `Enabled=false`, o projeto continua iniciando, mas uma cena `ai_video`
produz um erro acionável em vez de buscar silenciosamente um stock video. Nunca
coloque a chave em `appsettings.json` ou no repositório; preencha apenas o
`.env` local ou o gerenciador de segredos do ambiente.

## Banco de mídia — Pexels e Pixabay

Cenas `stock_video` pesquisam primeiro no Pexels e usam Pixabay como fallback.
Imagens-base das até duas cenas `ai_video` usam o provider de imagem
configurado, atualmente StockMedia:

```text
AiProviders__Image__Provider=StockMedia
```

StockMedia e vídeo por IA são capacidades independentes. O tipo `stock_video`
nunca é desviado para Vidu/Veo quando encontra um vídeo real. O tipo `ai_video`
nunca é resolvido como stock video: ele obtém uma imagem-base e usa
`AiVideoGeneration` para animá-la.

Para desenvolvimento offline, use:

```text
StockMedia__Mode=Fake
```

Nesse modo nenhuma API externa é chamada. Em desenvolvimento totalmente Fake,
configure `AiProviders__Image__Provider=Fake`,
`AiVideoGeneration__Enabled=true` e
`AiVideoGeneration__Provider=Fake`.

O padrão atual usa as buscas reais:

```text
StockMedia__Mode=Real
StockMedia__DownloadAssets=true
StockMedia__PreferredMediaType=Video
StockMedia__FallbackToImage=true
StockMedia__ImageFallbackAnimation__Enabled=true
StockMedia__ImageFallbackAnimation__Provider=ViduQ2
StockMedia__CacheMinutes=1440

AiProviders__Image__Provider=StockMedia

AiVideoGeneration__Enabled=true
AiVideoGeneration__Provider=ViduQ2
AiVideoGeneration__ImageToVideoModel=viduq2-turbo
AiVideoGeneration__ApiKey=...
AiVideoGeneration__MaxVideosPerProject=2

Pexels__ApiKey=...
Pixabay__ApiKey=...
```

Com essa combinação, stock video continua prioritário nas cenas
`stock_video`. Cenas `ai_video` pesquisam uma imagem-base e sempre tentam
convertê-la em vídeo por IA, respeitando o teto do projeto. Quando uma cena
`stock_video` não encontra vídeo compatível e recebe uma imagem, o mesmo
image-to-video só pode animá-la se ainda houver uma vaga livre nesse teto. O
Vidu não é chamado se `stock_video` já recebeu um vídeo real, nem para
`diagram` e `title`, que permanecem estáticos para preservar legibilidade.

Nas animações opcionais de fallback de `stock_video`, chave vazia, orçamento
esgotado, narração acima de dez segundos ou falha do Vidu conservam a imagem
com o zoom suave do FFmpeg.
Em `ai_video`, configuração ausente ou falha é exposta na cena porque não há
fallback silencioso para stock video. O asset animado mantém
provider/modelo/task do Vidu, mas a atribuição, licença e identificador da
imagem original continuam em `source.json`; por isso a mesma imagem também é
evitada ao regenerar o visual.

Crie as chaves nas páginas oficiais da
[API do Pexels](https://www.pexels.com/api/) e da
[API do Pixabay](https://pixabay.com/api/docs/). O cache padrão é de 24 horas,
como solicitado pelos termos da API do Pixabay.

Ao clicar em **Visual** novamente, o asset atualmente usado pela cena é
excluído da seleção, inclusive quando a lista veio do cache. Para vídeo, a busca
avalia até 30 resultados, descarta candidatos curtos demais para o áudio e
escolhe a duração válida mais próxima. Se o Pexels não tiver um vídeo
compatível, o Pixabay é consultado. Assim, corrigir `NeedsReview` normalmente
não exige gerar a voz novamente.

A prioridade é configurável:

```text
StockMedia__Providers__0__Name=Pexels
StockMedia__Providers__0__Enabled=true
StockMedia__Providers__0__Priority=1
StockMedia__Providers__1__Name=Pixabay
StockMedia__Providers__1__Enabled=true
StockMedia__Providers__1__Priority=2
```

A mídia é baixada e validada antes de entrar no render. Não há hotlink
permanente. Os arquivos ficam em:

```text
projects/{projectId}/scenes/{sceneId}/
  stock-pexels-{assetId}.mp4
  source.json
```

`source.json` e a coluna JSONB `Assets.SourceMetadataJson` guardam provedor,
identificador, página original, autor, licença, consulta, dimensões, duração e
datas de obtenção/download. A interface mostra links para a página original,
autor e licença, sem expor a URL de download.

Para adicionar outro provedor futuramente, implemente apenas o contrato e
registre a implementação em `IStockMediaProvider`:

```csharp
public sealed class WikimediaStockMediaProvider : IStockMediaProvider
{
    public string Name => "Wikimedia";

    public Task<StockMediaSearchResult> SearchAsync(
        StockMediaSearchRequest request,
        CancellationToken cancellationToken = default)
    {
        throw new NotImplementedException();
    }
}
```

Wikimedia e NASA não são registrados nesta versão.

## Variáveis de ambiente

As principais variáveis são:

```text
AiProviders__Text__Provider
AiProviders__Text__Model
AiProviders__Text__ApiKey

AiProviders__Speech__Provider
AiProviders__Speech__Model
AiProviders__Speech__ApiKey
AiProviders__Speech__VoiceId
AiProviders__Speech__LanguageCode
AiProviders__Speech__OutputFormat
AiProviders__Speech__Speed

AiProviders__Image__Provider

AiVideoGeneration__Enabled
AiVideoGeneration__Provider
AiVideoGeneration__Model
AiVideoGeneration__ImageToVideoModel
AiVideoGeneration__ApiKey
AiVideoGeneration__GoogleProjectId
AiVideoGeneration__Location
AiVideoGeneration__AspectRatio
AiVideoGeneration__Resolution
AiVideoGeneration__MaxVideosPerProject
AiVideoGeneration__GenerateAudio
AiVideoGeneration__PollIntervalSeconds
AiVideoGeneration__TimeoutMinutes
AiVideoGeneration__MaxDownloadBytes

SceneGeneration__DesiredProjectDurationSeconds
SceneGeneration__TargetSceneCount
SceneGeneration__MinSceneDurationSeconds
SceneGeneration__MaxSceneDurationSeconds
ScriptGeneration__WordsPerMinute
LongFormGeneration__Enabled
LongFormGeneration__TextModel
LongFormGeneration__RequestTimeoutMinutes
LongFormGeneration__EstimatedWordsPerMinute
LongFormGeneration__MinSceneDurationSeconds
LongFormGeneration__PreferredSceneDurationSeconds
LongFormGeneration__MaxSceneDurationSeconds
LongFormGeneration__StockMediaTargetPercent

EditorialQueue__Enabled
EditorialQueue__AutoPublish
EditorialQueue__PollIntervalMinutes
EditorialQueue__PipelinePollIntervalSeconds
EditorialQueue__MaxPublicationsPerDay
EditorialQueue__MaxQuestionsPerBatch
EditorialQueue__DefaultKind

Thumbnail__Enabled
Thumbnail__Width
Thumbnail__Height
Thumbnail__FontPath
Thumbnail__MaxLines
Thumbnail__Background__Provider
Thumbnail__Background__Model
Thumbnail__Background__ApiKey
Thumbnail__Background__Quality
Thumbnail__InstagramWidth
Thumbnail__InstagramHeight
Thumbnail__InstagramGenerationWidth
Thumbnail__InstagramGenerationHeight

YouTube__Enabled
YouTube__ClientId
YouTube__ClientSecret
YouTube__RedirectUri
YouTube__PrivacyStatus
YouTube__ContainsSyntheticMedia
YouTube__CategoryId

Ffmpeg__Transition__Enabled
Ffmpeg__Transition__Type
Ffmpeg__Transition__DurationSeconds
Ffmpeg__ImageMotion__Enabled
Ffmpeg__ImageMotion__ZoomPercent
Ffmpeg__ShortsIntro__Enabled
Ffmpeg__ShortsIntro__FilePath
Ffmpeg__ShortsIntro__Text
Ffmpeg__ShortsIntro__DurationSeconds
Ffmpeg__ShortsIntro__TextStartSeconds
Ffmpeg__ShortsIntro__TextFadeInSeconds
Ffmpeg__ShortsIntro__TextFadeOutSeconds
Ffmpeg__ShortsIntro__AudioVolume
Ffmpeg__BackgroundMusic__Enabled
Ffmpeg__BackgroundMusic__Source
Ffmpeg__BackgroundMusic__FilePath
Ffmpeg__BackgroundMusic__Volume
Ffmpeg__BackgroundMusic__DuckingEnabled

GOOGLE_APPLICATION_CREDENTIALS
StockMedia__Enabled
StockMedia__Mode
StockMedia__DownloadAssets
StockMedia__PreferredMediaType
StockMedia__FallbackToImage
StockMedia__ImageFallbackAnimation__Enabled
StockMedia__ImageFallbackAnimation__Provider
StockMedia__CacheMinutes
StockMedia__MaxDownloadBytes
StockMedia__Providers__0__Name
StockMedia__Providers__0__Enabled
StockMedia__Providers__0__Priority
Pexels__ApiKey
Pexels__BaseUrl
Pixabay__ApiKey
Pixabay__BaseUrl
Worker__MaxConcurrentTextJobs
Worker__MaxConcurrentSpeechJobs
Worker__MaxConcurrentVideoJobs
Worker__MaxAttempts
Worker__AbandonedJobTimeoutMinutes
Worker__AbandonedJobRecoveryIntervalSeconds
```

ASP.NET Core aceita qualquer propriedade de configuração com `__` separando
os níveis. A aplicação valida somente cada provedor ativo e falha ao iniciar
com uma mensagem segura se faltar uma configuração obrigatória.

## Fluxo e regeneração

1. `POST /projects` salva a pergunta e agenda `GenerateDraft`.
2. O worker cria roteiro, cenas, áudio, alinhamento, SRT e visuais.
3. A tela permite editar cada cena e acompanha os jobs por SSE; HTMX busca a
   partial quando uma mudança é confirmada.
4. Regenerar áudio substitui somente narração, alinhamento e legenda.
5. Regenerar vídeo substitui somente o visual e mantém o áudio.
6. `POST /projects/{id}/render` agenda a composição final no FFmpeg.

Editar a narração invalida áudio e legenda. Editar apenas o prompt invalida
somente o visual. Se o áudio exceder o vídeo em mais de aproximadamente 1,5 s,
a cena fica em `NeedsReview` e o render é bloqueado.

Retries do mesmo job `GenerateDraft` são incrementais. Roteiro, cenas,
thumbnail, áudios, legendas e visuais que já estejam persistidos e tenham
arquivo local válido são reutilizados; somente o que estiver ausente é gerado
novamente. Já o botão **Gerar tudo novamente** agenda um job novo e mantém o
comportamento explícito de recriar todas as etapas.

O botão de renderização mostra o motivo do bloqueio quando ainda houver uma
tarefa ativa ou alguma cena incompleta. O worker verifica periodicamente jobs
que permaneceram em `Running` após reinício ou interrupção. Depois do prazo,
eles são encerrados como falhos e uma cena que ainda possui áudio, legenda e
visual válidos volta automaticamente ao estado pronto.

```text
Worker__AbandonedJobTimeoutMinutes=30
Worker__AbandonedJobRecoveryIntervalSeconds=60
```

## Endpoints

```text
POST /projects
GET  /projects
GET  /projects/{id}
GET  /api/videos/{id}/costs

POST /projects/{id}/generate-script
POST /projects/{id}/generate-scenes
POST /projects/{id}/generate-audio
POST /projects/{id}/generate-assets
POST /projects/{id}/generate-draft
POST /projects/{id}/generate-thumbnail
POST /projects/{id}/generate-instagram-thumbnail
POST /projects/{id}/render
POST /projects/{id}/upload-youtube
POST /projects/{id}/delete
DELETE /projects/{id}

GET  /youtube/oauth/connect
GET  /youtube/oauth/callback

POST /scene/{id}/regenerate-audio
POST /scene/{id}/regenerate-video
POST /scene/{id}/regenerate
PUT  /scene/{id}
```

Exemplo:

```powershell
$body = [System.Text.Encoding]::UTF8.GetBytes(
  '{"question":"Por que o céu é azul?"}')

$project = Invoke-RestMethod `
  -Method Post `
  -Uri http://localhost:8080/projects `
  -ContentType 'application/json; charset=utf-8' `
  -Body $body

Invoke-RestMethod -Uri "http://localhost:8080/projects/$($project.id)"
```

## Rastreamento de custos das APIs

Cada chamada paga é registrada em `VideoApiUsages` antes do envio ao provedor.
O registro preserva projeto, cena, tentativa, operação, modelo, request/task ID,
estado, tokens, créditos, segundos, resolução, áudio e uma cópia JSON somente
dos metadados de uso. Prompts, respostas completas, chaves e mídia base64 não
são persistidos nessa tabela.

Os preços ficam em `ApiPrices` e são escolhidos pelo instante da chamada,
provedor, modelo, operação, resolução e presença de áudio. As migrations
`SeedPublicApiPrices` e `SeedGoogleTtsPricing` cadastram preços públicos
Standard/PAYG consultados nas datas registradas em cada versão:

| Provedor/modelo | Unidade | Preço público cadastrado |
| --- | --- | --- |
| OpenAI `gpt-5-nano` | 1 milhão de tokens | entrada US$ 0,05; cache US$ 0,005; saída US$ 0,40 |
| OpenAI `gpt-5.6-terra` | 1 milhão de tokens, contexto curto | entrada US$ 2,50; cache US$ 0,25; saída US$ 15,00 |
| OpenAI `gpt-image-2` | 1 milhão de tokens | texto de entrada US$ 5,00; cache US$ 1,25; imagem de saída US$ 30,00 |
| ElevenLabs `eleven_multilingual_v2` / `eleven_v3` | crédito/caractere faturável | US$ 0,0001, equivalente a US$ 0,10 por 1.000 caracteres |
| Google TTS `Standard` / `WaveNet` | caractere | US$ 0,000004, equivalente a US$ 4 por 1 milhão |
| Google TTS `Neural2` / `Polyglot` | caractere | US$ 0,000016, equivalente a US$ 16 por 1 milhão |
| Google TTS `Chirp3-HD` | caractere | US$ 0,00003, equivalente a US$ 30 por 1 milhão |
| Google TTS `Studio` | caractere | US$ 0,00016, equivalente a US$ 160 por 1 milhão |
| Vidu `viduq2` / `viduq2-turbo` | crédito retornado pela API | US$ 0,005 |
| Google `veo-3.1-generate-001` | segundo, 720p ou 1080p | US$ 0,20 sem áudio; US$ 0,40 com áudio |

Cada linha preserva `SourceUrl`, `Notes`, `EffectiveFrom` e `EffectiveTo`.
Snapshots datados do OpenAI, como `gpt-5-nano-2025-08-07`, reutilizam
automaticamente o preço do alias. Não edite uma versão histórica depois que ela
tiver sido usada; encerre-a em `EffectiveTo` e crie outra.

Exemplo para preencher uma versão OpenAI já criada:

```sql
UPDATE "ApiPrices"
SET "InputTokenPricePerMillion" = :input_price,
    "CachedInputTokenPricePerMillion" = :cached_input_price,
    "OutputTokenPricePerMillion" = :output_price,
    "Notes" = 'Valores conferidos em AAAA-MM-DD'
WHERE "Id" = '10000000-0000-0000-0000-000000000001';
```

Atualize os valores quando o fornecedor alterar a tabela oficial. ElevenLabs
suporta custo marginal e custo alocado da assinatura; Vidu usa créditos; Veo
usa segundos, resolução e áudio.
Quando faltam preço ou métricas, a chamada aparece como custo desconhecido em
vez de ser tratada como custo zero. O contrato
`IProviderCostReconciliationService` reserva a integração futura com faturas ou
relatórios oficiais.

## Arquivos e banco

```text
domain/                         entidades, estados e contratos
infrastructure/
  Configuration/               opções de providers, worker, storage e FFmpeg
  Costs/                       medição, calculadoras e resumo de custos
  DB/                          DbContext e migrations
  DependencyInjection/         composição dos serviços
  Media/                       FFmpeg e geração de placeholders
  Pipeline/                    orquestração do projeto por cenas
  Providers/
    Common/                    suporte HTTP compartilhado
    Images/                    implementação Fake de imagens
    Speech/                    Fake, ElevenLabs e Google Cloud TTS
    StockMedia/                Pexels, Pixabay, Fake, cache, seleção e download
    Text/                      Fake e OpenAI
    Video/                     Fake, Google Veo, Vidu Q2 e duração
  Realtime/                    LISTEN/NOTIFY e distribuição de eventos do projeto
  Storage/                     armazenamento local seguro
web/                            APIs, Razor Pages, HTMX, SSE e CSS
workers/                        consumidor da fila persistida
tests/                          testes de seleção, Fakes e pipeline

data/assets/
  projects/{projectId}/
    scenes/{sceneId}/
      narration.wav ou narration.mp3
      alignment.json
      subtitle.srt
      source.json
      stock-{provider}-{assetId}.mp4 ou .jpg
      visual.png ou visual.mp4
    output/final.mp4
```

A fila usa `ProjectJobs`. A migration inicial também atualiza, sem apagar
dados, bancos antigos que haviam sido criados por `EnsureCreated`. A migration
`AddStockMediaSourceMetadata` adiciona o manifesto JSONB de origem aos assets e
`AddApiCostTracking` adiciona medições e preços versionados.
`SeedPublicApiPrices` preenche os preços públicos vigentes e recalcula usos
históricos que ainda estavam com custo desconhecido.

Comandos manuais de migration:

```powershell
dotnet tool restore
dotnet tool run dotnet-ef database update `
  --project infrastructure/VideoMaker.Infrastructure.csproj `
  --startup-project web/VideoMaker.Web.csproj
```

## Executar sem Docker

É necessário:

- .NET 9 SDK;
- PostgreSQL acessível por `ConnectionStrings__Default`;
- FFmpeg no `PATH` ou em `Ffmpeg__ExecutablePath`;
- o mesmo `AssetStorage__RootPath` para web e worker.

Em terminais separados:

```powershell
dotnet run --project web/VideoMaker.Web.csproj
dotnet run --project workers/VideoMaker.Worker.csproj
```

## Build e testes

Build:

```powershell
dotnet restore VideoMaker.slnx
dotnet build VideoMaker.slnx -c Release --no-restore
```

Os testes de mídia precisam de FFmpeg. A forma reproduzível é:

```powershell
docker build -f tests/Dockerfile -t videomaker-tests .
docker run --rm videomaker-tests
```

Os testes automatizados nunca chamam APIs pagas. Para validar contas reais,
ative conscientemente um provedor em um ambiente de desenvolvimento e monitore
as cobranças e quotas.

## Segurança, custos e limitações

- chaves e credenciais ficam somente no backend;
- tokens OAuth do YouTube são criptografados com chaves persistidas fora da
  pasta pública de assets;
- respostas base64 e tokens não são registrados;
- caminhos de mídia são relativos e confinados ao diretório de storage;
- argumentos do FFmpeg usam `ProcessStartInfo.ArgumentList`;
- chamadas externas respeitam timeout, cancelamento e retry somente para
  timeout, HTTP 429, HTTP 5xx ou falha transitória;
- as estimativas locais dependem dos preços configurados e não substituem a
  fatura oficial do provedor;
- a aplicação ainda não possui autenticação geral de usuários; o endpoint de
  custos segue o mesmo controle de acesso local dos demais endpoints;
- imagens reais, clonagem de voz na UI, WebSocket, SignalR e storage R2/S3 não
  fazem parte desta etapa; SSE já atende a atualização unidirecional do
  workspace.
