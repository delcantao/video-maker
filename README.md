# AI Video Factory

Sistema web que transforma uma pergunta em um projeto editável de vídeo
educativo por cenas. O pipeline gera roteiro estruturado, plano de cenas,
narração, alinhamento, legendas, mídia visual e MP4 final.

Texto, voz e vídeo podem usar provedores Fake ou reais de forma independente:

- texto: Fake ou OpenAI Responses API;
- voz: Fake ou ElevenLabs com timestamps;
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

## Quantidade e duração das cenas

O planejamento é configurado na seção `SceneGeneration`, presente no
`appsettings.json` do site e do worker:

```json
{
  "SceneGeneration": {
    "DesiredProjectDurationSeconds": 60,
    "TargetSceneCount": 10,
    "MinSceneDurationSeconds": 5,
    "MaxSceneDurationSeconds": 8
  }
}
```

O Fake e a OpenAI geram exatamente `TargetSceneCount` cenas. As durações
planejadas são distribuídas entre os limites configurados e somam
`DesiredProjectDurationSeconds`. A combinação precisa ser possível; por
exemplo, 10 cenas de 5 a 8 segundos aceitam uma duração total entre 50 e 80
segundos. Uma configuração incoerente impede a aplicação de iniciar e informa
qual campo deve ser corrigido.

Em Docker ou `.env`, use:

```text
SceneGeneration__DesiredProjectDurationSeconds=60
SceneGeneration__TargetSceneCount=10
SceneGeneration__MinSceneDurationSeconds=5
SceneGeneration__MaxSceneDurationSeconds=8
```

Esses valores controlam o planejamento. Depois que a narração é sintetizada, a
duração real do áudio passa a ser a duração efetiva da cena para evitar cortes.
Se o Google Veo for reativado, o próprio adaptador ainda normaliza seus vídeos
para as durações aceitas pelo provedor (4, 6 ou 8 segundos).

## Transições e movimento visual

O render final usa uma transição real entre as cenas, sem sobrepor as
narrações. O padrão é um `fade` de 0,6 segundo. Imagens estáticas recebem um
zoom suave alternado de aproximação e afastamento; a primeira cena entra com
fade-in e a última termina com fade-out.

```json
{
  "Ffmpeg": {
    "Transition": {
      "Enabled": true,
      "Type": "fade",
      "DurationSeconds": 0.6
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
Ffmpeg__Transition__DurationSeconds=0.6
Ffmpeg__ImageMotion__Enabled=true
Ffmpeg__ImageMotion__ZoomPercent=4
```

Também estão disponíveis `fadeblack`, `fadewhite`, `dissolve`, `smoothleft`,
`smoothright`, `smoothup` e `smoothdown`. A duração aceita vai até 2 segundos
e é automaticamente reduzida quando houver uma cena muito curta.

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

1. `IThumbnailBriefGenerationService` cria uma pergunta curta e seleciona
   palavras para destaque, sem usar o provedor principal do roteiro;
2. `IThumbnailBackgroundGenerationService` gera somente o fundo;
3. `ThumbnailComposer` redimensiona o fundo e aplica a pergunta localmente;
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
    "Text": {
      "Provider": "OpenAI",
      "Model": "gpt-5-nano",
      "ApiKey": ""
    },
    "Background": {
      "Provider": "OpenAI",
      "Model": "gpt-image-2",
      "ApiKey": "",
      "Quality": "medium"
    }
  }
}
```

O texto da thumbnail usa por padrão o provedor OpenAI com `gpt-5-nano`,
independentemente do modelo escolhido em `AiProviders:Text`. Tanto
`Thumbnail:Text:ApiKey` quanto `Thumbnail:Background:ApiKey`, quando vazios,
reutilizam `AiProviders:Text:ApiKey`. Para substituir a fonte, informe o caminho absoluto
ou relativo ao diretório publicado de qualquer `.ttf` ou `.otf`. A fonte padrão
é Bebas Neue, distribuída sob SIL Open Font License em `assets/fonts`.

Use `Thumbnail__Text__Provider=Fake` e
`Thumbnail__Background__Provider=Fake` para testes sem chamadas externas.

Além da saída 16:9 do YouTube, a tela do projeto permite gerar sob demanda uma
capa 4:5 para o feed do Instagram. Ela usa o mesmo briefing, provedor e
compositor, mas é salva separadamente em 1080×1350 e não substitui a thumbnail
do vídeo:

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
YouTube__PrivacyStatus=private
YouTube__CategoryId=27
```

Para produção, use HTTPS e troque o Redirect URI tanto no Google Cloud quanto
na configuração da aplicação. São solicitados os escopos `youtube.upload` e
`youtube.readonly`. A visibilidade padrão é `private`; altere conscientemente
para `unlisted` ou `public` se desejar.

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

Configuração mínima:

```dotenv
Shorts__Enabled=false
Shorts__AutoPublish=true
Shorts__PollIntervalMinutes=15
Shorts__PipelinePollIntervalSeconds=5
Shorts__MaxVideosPerDay=6
Shorts__SimilarityThreshold=0.90
Shorts__MinimumLikes=0
Shorts__DesiredDurationSeconds=45
Shorts__TargetSceneCount=6
Shorts__MinSceneDurationSeconds=5
Shorts__MaxSceneDurationSeconds=9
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
```

A voz deve ser criada ou escolhida manualmente no ElevenLabs; informe seu
`VoiceId`. Se `eleven_v3` não estiver disponível na conta, altere apenas
`AiProviders__Speech__Model`, por exemplo para `eleven_multilingual_v2`.

O sistema usa a rota HTTP com timestamps, salva um áudio por cena e grava o
alinhamento bruto em `alignment.json`. Clonagem de voz não faz parte da
interface.

Use uma voz clonada somente com autorização expressa do titular da voz.

### Google Veo 3.1

```text
AiProviders__Video__Provider=GoogleVeo
AiProviders__Video__Model=veo-3.1-generate-001
AiProviders__Video__GoogleProjectId=meu-projeto
AiProviders__Video__Location=us-central1
AiProviders__Video__AspectRatio=16:9
AiProviders__Video__Resolution=1080p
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

Quando `AiProviders__Video__Provider=GoogleVeo`, o Veo é usado somente em cenas
`ai_video`. Durações são normalizadas para 4, 6 ou 8 segundos. O worker inicia
a operação, consulta o status e baixa o MP4; o navegador apenas acompanha o
estado pelo HTMX.

### Vidu Q2

O Vidu é uma alternativa de vídeo de IA para cenas `ai_video`. A integração usa
o endpoint assíncrono oficial, consulta o `task_id` até a conclusão e salva o
MP4 imediatamente no armazenamento local:

```text
AiProviders__Video__Provider=ViduQ2
AiProviders__Video__Model=viduq2
AiProviders__Video__ImageToVideoModel=viduq2-turbo
AiProviders__Video__ApiKey=sua-chave
AiProviders__Video__AspectRatio=16:9
AiProviders__Video__Resolution=1080p
AiProviders__Video__PollIntervalSeconds=10
AiProviders__Video__TimeoutMinutes=15
```

`viduq2` é usado para text-to-video. Quando `FirstFrameImagePath` estiver
presente, o adaptador muda para image-to-video com `viduq2-turbo`, aceitando
PNG, JPEG ou WebP local em Base64. A duração é limitada ao intervalo suportado
de 1 a 10 segundos. Áudio e BGM do Vidu ficam desativados porque a pipeline já
aplica narração e música separadamente.

A chave somente é obrigatória quando `ViduQ2` for o provedor ativo. Até ela ser
configurada, mantenha `AiProviders__Video__Provider=StockMedia` ou `Fake`.
Nunca coloque a chave em `appsettings.json` ou no repositório; preencha apenas
o `.env` local ou o gerenciador de segredos do ambiente.

## Banco de mídia — Pexels e Pixabay

Cenas `stock_video` pesquisam primeiro no Pexels e usam Pixabay como fallback.
Os tipos `ai_video` e `ai_image` também usam o banco de mídia quando seus
provedores visuais estão configurados como `StockMedia`, que é o padrão atual:

```text
AiProviders__Video__Provider=StockMedia
AiProviders__Image__Provider=StockMedia
```

Nesse modo, `ai_video` exige um vídeo real. `ai_image`, `diagram` e `title`
usam imagens reais do banco, eliminando placeholders do fluxo configurado como
`StockMedia`. Os provedores de IA não foram removidos: para voltar ao Veo no
futuro, altere somente
`AiProviders__Video__Provider=GoogleVeo` e configure suas credenciais.

Para desenvolvimento offline, use:

```text
StockMedia__Mode=Fake
```

Nesse modo nenhuma API externa é chamada. O adaptador visual de vídeo requer
`StockMedia__Mode=Real`; portanto, em desenvolvimento totalmente Fake, configure
também `AiProviders__Video__Provider=Fake` e
`AiProviders__Image__Provider=Fake`.

O padrão atual usa as buscas reais:

```text
StockMedia__Mode=Real
StockMedia__DownloadAssets=true
StockMedia__PreferredMediaType=Video
StockMedia__FallbackToImage=true
StockMedia__CacheMinutes=1440

Pexels__ApiKey=...
Pixabay__ApiKey=...
```

Crie as chaves nas páginas oficiais da
[API do Pexels](https://www.pexels.com/api/) e da
[API do Pixabay](https://pixabay.com/api/docs/). O cache padrão é de 24 horas,
como solicitado pelos termos da API do Pixabay.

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

AiProviders__Video__Provider
AiProviders__Video__Model
AiProviders__Video__ApiKey
AiProviders__Video__ImageToVideoModel
AiProviders__Video__GoogleProjectId
AiProviders__Video__Location
AiProviders__Video__AspectRatio
AiProviders__Video__Resolution
AiProviders__Video__GenerateAudio
AiProviders__Video__PollIntervalSeconds
AiProviders__Video__TimeoutMinutes
AiProviders__Video__MaxDownloadBytes
AiProviders__Image__Provider

SceneGeneration__DesiredProjectDurationSeconds
SceneGeneration__TargetSceneCount
SceneGeneration__MinSceneDurationSeconds
SceneGeneration__MaxSceneDurationSeconds

Thumbnail__Enabled
Thumbnail__Width
Thumbnail__Height
Thumbnail__FontPath
Thumbnail__MaxLines
Thumbnail__Text__Provider
Thumbnail__Text__Model
Thumbnail__Text__ApiKey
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
YouTube__CategoryId

Ffmpeg__Transition__Enabled
Ffmpeg__Transition__Type
Ffmpeg__Transition__DurationSeconds
Ffmpeg__ImageMotion__Enabled
Ffmpeg__ImageMotion__ZoomPercent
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
3. A tela permite editar cada cena e acompanha os jobs por polling HTMX.
4. Regenerar áudio substitui somente narração, alinhamento e legenda.
5. Regenerar vídeo substitui somente o visual e mantém o áudio.
6. `POST /projects/{id}/render` agenda a composição final no FFmpeg.

Editar a narração invalida áudio e legenda. Editar apenas o prompt invalida
somente o visual. Se o áudio exceder o vídeo em mais de aproximadamente 1,5 s,
a cena fica em `NeedsReview` e o render é bloqueado.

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
provedor, modelo, operação, resolução e presença de áudio. A migration
`SeedPublicApiPrices` cadastra os preços públicos Standard/PAYG consultados em
2026-07-26 para os modelos integrados atualmente:

| Provedor/modelo | Unidade | Preço público cadastrado |
| --- | --- | --- |
| OpenAI `gpt-5-nano` | 1 milhão de tokens | entrada US$ 0,05; cache US$ 0,005; saída US$ 0,40 |
| OpenAI `gpt-5.6-terra` | 1 milhão de tokens, contexto curto | entrada US$ 2,50; cache US$ 0,25; saída US$ 15,00 |
| OpenAI `gpt-image-2` | 1 milhão de tokens | texto de entrada US$ 5,00; cache US$ 1,25; imagem de saída US$ 30,00 |
| ElevenLabs `eleven_multilingual_v2` / `eleven_v3` | crédito/caractere faturável | US$ 0,0001, equivalente a US$ 0,10 por 1.000 caracteres |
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
    Speech/                    Fake e ElevenLabs
    StockMedia/                Pexels, Pixabay, Fake, cache, seleção e download
    Text/                      Fake e OpenAI
    Video/                     Fake, Google Veo, Vidu Q2 e duração
  Storage/                     armazenamento local seguro
web/                            APIs, Razor Pages, HTMX e CSS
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
  fazem parte desta etapa.
