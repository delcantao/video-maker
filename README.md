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

O Veo é usado somente em cenas `ai_video`. Durações são normalizadas para 4, 6
ou 8 segundos. Cenas `ai_image`, `diagram`, `title` e `stock_video` continuam
usando seus respectivos fluxos de imagem ou banco de mídia. O worker inicia a
operação, consulta o status e baixa o MP4; o navegador apenas acompanha o
estado pelo HTMX.

## Banco de mídia — Pexels e Pixabay

Cenas `stock_video` pesquisam primeiro no Pexels e usam Pixabay como fallback.
Se nenhum vídeo for encontrado e `FallbackToImage` estiver ativo, a mesma
ordem é repetida para imagens.

O padrão continua seguro para desenvolvimento:

```text
StockMedia__Mode=Fake
```

Nesse modo nenhuma API externa é chamada. Para ativar as buscas reais:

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
AiProviders__Video__GoogleProjectId
AiProviders__Video__Location
AiProviders__Video__AspectRatio
AiProviders__Video__Resolution
AiProviders__Video__GenerateAudio
AiProviders__Video__PollIntervalSeconds
AiProviders__Video__TimeoutMinutes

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

## Endpoints

```text
POST /projects
GET  /projects
GET  /projects/{id}

POST /projects/{id}/generate-script
POST /projects/{id}/generate-scenes
POST /projects/{id}/generate-audio
POST /projects/{id}/generate-assets
POST /projects/{id}/generate-draft
POST /projects/{id}/render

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

## Arquivos e banco

```text
domain/                         entidades, estados e contratos
infrastructure/
  Configuration/               opções de providers, worker, storage e FFmpeg
  Data/                        DbContext e migrations
  DependencyInjection/         composição dos serviços
  Media/                       FFmpeg e geração de placeholders
  Pipeline/                    orquestração do projeto por cenas
  Providers/
    Common/                    suporte HTTP compartilhado
    Images/                    implementação Fake de imagens
    Speech/                    Fake e ElevenLabs
    StockMedia/                Pexels, Pixabay, Fake, cache, seleção e download
    Text/                      Fake e OpenAI
    Video/                     Fake, Google Veo e normalização de duração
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
`AddStockMediaSourceMetadata` adiciona o manifesto JSONB de origem aos assets.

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
- respostas base64 e tokens não são registrados;
- caminhos de mídia são relativos e confinados ao diretório de storage;
- argumentos do FFmpeg usam `ProcessStartInfo.ArgumentList`;
- chamadas externas respeitam timeout, cancelamento e retry somente para
  timeout, HTTP 429, HTTP 5xx ou falha transitória;
- OpenAI, ElevenLabs, Google Cloud e armazenamento externo podem gerar custos,
  que não estão incluídos no projeto;
- imagens reais, clonagem de voz na UI, WebSocket, SignalR e storage R2/S3 não
  fazem parte desta etapa.
