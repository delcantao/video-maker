# Arquitetura

Documento permanente da arquitetura implementada do AI Video Factory.
Atualizado em 28 de julho de 2026.

## Objetivo do sistema

O sistema transforma perguntas ou ideias em projetos editáveis de vídeos
educativos. O resultado é construído por cenas e pode incluir roteiro,
narração, alinhamento, legenda, mídia visual, thumbnail, música, MP4 final e
publicação no YouTube.

Há três formatos de projeto:

- vídeo curto padrão, em 16:9 e com duração configurada;
- vídeo longo, em 16:9 e com duração derivada do roteiro;
- YouTube Short, em 9:16, originado de comentário ou ideia manual.

## Visão de execução

```mermaid
flowchart LR
    U["Usuário no navegador"] --> W["Web: Razor Pages + HTMX + SSE"]
    W --> DB[("PostgreSQL + pgvector")]
    DB -- "LISTEN/NOTIFY" --> W
    W --> VOL[("Storage compartilhado")]
    WK["Worker de jobs"] --> DB
    WK --> VOL
    WK --> AI["Providers de texto, voz, imagem e vídeo"]
    WK --> SM["Pexels e Pixabay"]
    WK --> YT["YouTube Data API"]
    WK --> FF["FFmpeg + ImageSharp"]
    FF --> VOL
```

No Docker Compose:

- `db` executa PostgreSQL com a extensão pgvector;
- `web` serve a interface e os endpoints na porta 8080;
- `worker` consome jobs, chama providers e executa FFmpeg;
- volumes persistem PostgreSQL e `data/`;
- web e worker aplicam migrations pendentes ao iniciar.

## Organização da solução

| Projeto | Responsabilidade |
| --- | --- |
| `domain` | Modelo do domínio, estados, requests, resultados e contratos |
| `infrastructure` | EF Core, providers, pipeline, storage, render, custos e automações |
| `web` | Razor Pages, endpoints, view models, HTMX, JavaScript e CSS |
| `workers` | Consumo concorrente de jobs, retries e ciclos de Shorts |
| `tests` | Testes sem dependência de APIs externas reais |

`web` e `workers` dependem de `infrastructure`; `infrastructure` depende de
`domain`. O domínio contém o contrato compartilhado e o tipo vetorial usado
pelos embeddings.

## Modelo persistido

O agregado principal é `VideoProject`:

- possui um snapshot do personagem narrador;
- identifica o formato como rápido, longo ou YouTube Short em `Kind`;
- possui no máximo um `Script`;
- contém `Scenes`, `ProjectJobs` e `VideoApiUsages`;
- referencia os arquivos finais e os metadados de publicação;
- pode estar associado a um `GeneratedVideo` do fluxo de Shorts.

Cada `Scene` possui:

- ordem, narração, duração planejada e durações reais;
- tipo e prompt visual;
- status operacional;
- assets de áudio, imagem/vídeo e legenda;
- manifesto de origem quando usa mídia de terceiros.

A fila principal usa `ProjectJobs`. Status, tentativas, disponibilidade,
início, conclusão e erro são persistidos. Isso permite retry e recuperação
após reinício ou hibernação.

O subsistema de ideias e Shorts usa:

- `Comments` para comentários importados;
- `Questions` para perguntas detectadas ou ideias manuais;
- `Embeddings` em pgvector;
- `QuestionClusters` para agrupamento e ranking;
- `GeneratedVideos`, `VideoGenerationJobs` e `Publications` para o fluxo
  automatizado de produção e publicação.

Custos usam `VideoApiUsages` e `ApiPrices`.

## Pipeline de vídeo padrão

```mermaid
flowchart TD
    Q["Criar projeto com pergunta e personagem"] --> J["Job GenerateDraft"]
    J --> S["Gerar roteiro estruturado"]
    S --> C["Planejar exatamente N cenas"]
    C --> T["Gerar thumbnail 16:9"]
    T --> A["Gerar voz, alinhamento e SRT"]
    A --> V["Buscar ou gerar visual"]
    V --> R{"Todas as cenas válidas?"}
    R -- "não" --> E["Editar ou regenerar cena"]
    E --> R
    R -- "sim" --> F["Renderizar com FFmpeg"]
    F --> P["MP4 final"]
    P --> Y["Upload opcional ao YouTube"]
```

`GenerateDraft` leva o projeto até `WaitingApproval`, não até publicação.
Roteiro, cenas, áudio, visuais e thumbnails também podem ser enfileirados
separadamente.

Na primeira tentativa, `GenerateDraft` recria todas as etapas, que é o
comportamento esperado para a ação explícita **Gerar tudo novamente**. Em uma
nova tentativa do mesmo job, o pipeline funciona por checkpoints: preserva o
roteiro e as cenas persistidos, mantém a thumbnail cujo arquivo ainda existe e
gera somente os áudios, legendas ou visuais ausentes. A validação combina o
registro no banco com a existência do arquivo no storage; assim, uma linha de
asset órfã não impede sua recuperação. Cada nova cena é anexada uma única vez
ao agregado pelo relacionamento do EF Core, evitando executar duas vezes a
mesma etapa no mesmo processo.

### Roteiro

O provider de texto recebe pergunta, idioma, duração, público, estilo,
observações e prompt do personagem. A quantidade aproximada é calculada pela
configuração `ScriptGeneration:WordsPerMinute`, atualmente 165 palavras por
minuto, limitada entre 80 e 1.200 palavras nos formatos com duração definida.

No formato `LongForm`, `TextModel` recebe o modelo configurado em
`LongFormGeneration`, atualmente `gpt-5.6-sol`. O prompt não informa duração ou
quantidade de palavras: pede cobertura completa sem repetição ou preenchimento.
Depois da resposta, `LongFormProjectPlanner` estima a duração pela contagem de
palavras e calcula uma quantidade de cenas compatível com os limites por cena.
Assim, a aplicação não define um teto fixo; o tamanho útil retornado pelo
provider determina o plano persistido.

A resposta usa JSON estruturado e precisa:

- criar também um título curto, específico e forte para o vídeo e a thumbnail;
- responder diretamente à pergunta;
- apresentar começo, desenvolvimento e conclusão sem esses rótulos;
- ser natural para narração;
- abrir com um gancho de até 14 palavras, narrável em 2–3 segundos;
- manter cadência ágil, preferindo frases de 8–16 palavras e pouca pontuação
  que provoque pausas;
- explicar termos e usar exemplos somente quando sustentados;
- evitar repetições, CTA genérico, Markdown e fatos inventados.

### Cenas e duração

O planejador recebe duração total, quantidade de cenas e mínimo/máximo por
cena. A combinação é validada antes do uso. A geração deve retornar exatamente
a quantidade solicitada.

O perfil padrão de vídeos normais usa 60 segundos, 12 cenas de 3–6 segundos e
mudança visual clara entre cenas. Esses valores são copiados para o projeto na
criação; projetos existentes conservam o planejamento original.

O perfil longo deriva duração e quantidade do roteiro. O padrão usa cenas de
8–12 segundos, prefere 10 segundos e cresce o número de cenas conforme o texto.
O planejador escolhe um número que mantém a duração total matematicamente
possível dentro desses limites.

Para Shorts, a sugestão de duração do briefing é restringida à capacidade
configurada antes de criar o projeto e novamente ao retomar projetos antigos.
Na configuração atual, seis cenas de 5–9 segundos aceitam 30–54 segundos.

Após a síntese:

- `AudioDurationSeconds` registra a duração real;
- a duração efetiva acompanha a voz para evitar cortes;
- um visual significativamente menor que o áudio leva a `NeedsReview`;
- o render fica bloqueado até a correção.

Editar narração remove a validade de áudio, alinhamento e SRT. Editar somente o
prompt remove a validade do visual. Regenerações são jobs específicos.

### Visuais

O provider é selecionado por configuração:

| Capacidade | Implementações existentes | Padrão atual |
| --- | --- | --- |
| Texto | Fake, OpenAI Responses API | configurável |
| Voz | Fake, ElevenLabs, Google Cloud TTS | configurável |
| Vídeo IA | desativado, Fake, Google Veo 3.1, Vidu Q2 | configurável em `AiVideoGeneration` |
| Imagem de cena | Fake, StockMedia | StockMedia |
| Título do vídeo e da thumbnail | resposta do roteiro | mesmo provider/modelo do roteiro |
| Fundo de thumbnail | Fake, OpenAI Image API | OpenAI / `gpt-image-2` |
| Embedding | Fake, OpenAI | OpenAI nos Shorts |

Stock media consulta Pexels por prioridade e Pixabay como fallback. Em modo
real, o arquivo é baixado e validado; não há hotlink permanente. A origem fica
em `source.json` e em `Assets.SourceMetadataJson`.

No formato longo, o planejamento visual pede aproximadamente 75% de
`stock_video`. IA, diagramas e títulos ficam reservados a ideias abstratas,
processos invisíveis, períodos sem registro adequado ou outros trechos em que
a mídia real não comunique o conteúdo com fidelidade. Essa distribuição é uma
meta configurável, não a troca do provider padrão.

Quando `AiVideoGeneration` está habilitado, o schema enviado ao provider de
texto remove `ai_image` e admite no máximo
`AiVideoGeneration:MaxVideosPerProject` cenas `ai_video`, atualmente duas. As
demais fotografias e ilustrações usam `stock_video` pronto do Pexels/Pixabay.
O pipeline reaplica esse teto depois da resposta estruturada, portanto não
confia apenas no prompt. `diagram` e `title` permanecem estáticos. Com vídeo IA
desabilitado, `ai_video` e `ai_image` são omitidos e as cenas fotográficas usam
`stock_video`.

Na regeneração, o asset atual da cena é excluído da seleção mesmo quando os
resultados vierem do cache. A busca de vídeo considera até 30 candidatos,
elimina os que ficariam abaixo do áudio além da tolerância do render e escolhe
a duração válida mais próxima. Se o primeiro provider não tiver candidato
compatível, o próximo provider é consultado antes do fallback para imagem.

StockMedia e vídeo por IA têm configuração e roteamento independentes.
`stock_video` busca vídeos reais no Pexels/Pixabay e não resolve
`IVideoGenerationService`. `ai_video` primeiro solicita ao
`IImageGenerationService` uma imagem-base coerente com o prompt da cena e,
depois, envia essa imagem local como primeiro frame ao provider configurado em
`AiVideoGeneration`.

O pedido image-to-video reutiliza o prompt visual e acrescenta restrições para
preservar sujeito, ambiente e identidade do primeiro frame, criar movimento
natural e evitar morphing, texto, logos ou elementos desconectados. O vídeo
final preserva no manifesto a proveniência da imagem-base. Se vídeo IA estiver
desativado ou sem credencial, `ai_video` falha com mensagem acionável em vez de
ser mascarado por um stock video.

Veo e Vidu continuam substituíveis pela mesma interface. O áudio desses
providers permanece desativado porque voz e música são compostas depois.

Em cenas `stock_video`, vídeos reais continuam sendo a primeira escolha. Se
Pexels e Pixabay não tiverem um vídeo compatível e o fallback da busca retornar
uma imagem, `IStockMediaImageAnimator` tenta transformá-la em vídeo com Vidu Q2
image-to-video. A chamada só ocorre com a opção habilitada, chave configurada,
narração de até dez segundos e orçamento disponível dentro do mesmo limite por
projeto. Chave ausente, teto atingido, duração maior ou erro do Vidu mantém a
imagem estática, que o FFmpeg continua movimentando suavemente.
`diagram` e `title` permanecem estáticos para não comprometer sua legibilidade.

O asset final animado registra provider, modelo e task ID do Vidu, enquanto
`SourceMetadataJson` preserva autor, licença, página e identificador da imagem
Pexels/Pixabay. A regeneração lê esse manifesto para não selecionar novamente a
mesma imagem. Cenas que já encontraram stock video não passam pelo Vidu.

### Voz

ElevenLabs usa a resposta com timestamps para produzir um arquivo por cena e
`alignment.json`. `previous_text` e `next_text` só são enviados quando o modelo
aceita; eles são omitidos para `eleven_v3`. `voice_settings.speed` é
configurável entre 0.7 e 1.2 e usa 1.08 no perfil atual.

Google Cloud TTS é uma implementação alternativa de
`ITextToSpeechService`. O worker autentica por ADC com o escopo
`cloud-platform`, envia SSML à rota síncrona `v1beta1`, solicita `LINEAR16` e
persiste WAV. Marcas `SSML_MARK` fornecem alinhamento por palavra; famílias que
não retornam essas marcas usam alinhamento proporcional calculado sobre a
duração real do WAV. A configuração continua em `AiProviders:Speech`, portanto
somente um provider de voz fica ativo por ambiente.

### Thumbnails

O fluxo tem três responsabilidades:

1. a geração do roteiro cria e persiste o título definitivo; ao regenerar a
   thumbnail, o serviço reutiliza `Script.Title` sem nova chamada de texto e
   escolhe localmente as palavras de destaque;
2. `IThumbnailBackgroundGenerationService` cria somente o fundo, com área
   central limpa, cores coerentes com o tema em vez de paleta fixa e sem texto;
3. `ThumbnailComposer` usa ImageSharp para compor o texto localmente.

A saída do YouTube é 1280×720. A saída opcional do Instagram é gerada
separadamente e recortada para 1080×1350. A fonte, os providers e os modelos
do fundo são substituíveis por configuração.

### Render

`FfmpegVideoRenderer` compõe os assets locais:

- acrescenta aos Shorts a vinheta vertical de dois segundos antes da primeira
  cena, compondo “Inaê Responde” com a fonte configurada para thumbnails;
- normaliza cada visual para a duração da cena;
- sobrepõe o SRT somente quando `VideoProject.BurnSubtitles` estiver ativo;
- aplica movimento suave em imagens;
- aplica transição entre cenas sem sobrepor narrações;
- usa fade-in na primeira cena e fade-out na última;
- adiciona uma faixa da playlist em rodízio;
- repete e corta a música na duração exata;
- reduz a música durante a fala quando ducking está habilitado.

O SRT continua sendo gerado e armazenado mesmo quando não é queimado no MP4.
A opção é persistida por projeto e começa desativada. Shorts automáticos usam
`Shorts:BurnSubtitles`, também desativado por padrão.

O arquivo-base da vinheta fica em `assets/video/shorts/intro-2s.mp4` e é
empacotado com o worker. O título aparece durante a explosão, com contorno e
sombra, enquanto o áudio original da vinheta é preservado em volume
configurável. A introdução é aplicada somente a `YouTubeShort`, adiciona dois
segundos ao MP4 final e não altera a duração planejada das cenas.

O MP4 final fica em `projects/{projectId}/output/final.mp4`.

## YouTube

O OAuth é de aplicação Web. Access e refresh tokens são protegidos com ASP.NET
Core Data Protection; as chaves ficam no storage persistente e fora da rota
pública.

As permissões são independentes:

| Escopo | Uso |
| --- | --- |
| `youtube.upload` | Upload de vídeo e thumbnail |
| `youtube.readonly` | Identificação do canal conectado |
| `youtube.force-ssl` | Leitura de comentários |

A UI mostra o canal conectado. Falta de permissão de comentários pausa apenas
a importação automática; não bloqueia upload.

O upload é recomeçável. O ID do vídeo é persistido assim que o envio termina.
Se uma etapa posterior falhar, o usuário pode tentar novamente sem renderizar
e sem reenviar o MP4 já aceito pelo YouTube.

O roteiro estruturado persiste título, descrição curta e hashtags de publicação.
O compositor de descrição adiciona tags do canal e do formato e o CTA fixo,
sem copiar a narração completa. O upload usa privacidade pública por padrão e
declara `status.containsSyntheticMedia=true` no recurso `videos.insert`.

## Shorts e ideias

```mermaid
flowchart TD
    C["Comentários do próprio canal"] --> H["Exigir hashtag configurada"]
    H --> F["Remover hashtag, filtrar spam e perguntas vagas"]
    M["Ideia manual"] --> N["Normalizar e enriquecer com IA"]
    F --> E["Gerar embedding"]
    N --> E
    E --> D{"Duplicidade semântica?"}
    D -- "sim" --> RV["Revisar, substituir ou mudar abordagem"]
    D -- "não" --> AP["Aprovar"]
    RV --> AP
    AP --> CL["Agrupar e ranquear"]
    CL --> L["Aplicar limite diário"]
    L --> SP["Criar projeto Short 9:16"]
    SP --> VP["Pipeline normal de vídeo"]
    VP --> PY["Publicação opcional no YouTube"]
```

Ideias manuais podem ser editadas, ter a análise repetida, ser aprovadas apesar
de duplicidade, substituir item ainda não iniciado, gerar outra abordagem ou
entrar imediatamente na fila.

No PostgreSQL, a busca do vizinho semântico ordena pela distância de cosseno
diretamente no `IQueryable`; o provider traduz a expressão para o operador
pgvector `<=>` antes da projeção do resultado. A implementação InMemory mantém
o cálculo local apenas para testes. Falhas individuais de análise são
registradas em `Comments.RejectionReason`, limitadas ao tamanho da coluna, sem
impedir as etapas seguintes do ciclo.

Comentários do YouTube só seguem para embedding quando contêm
`Shorts:RequiredHashtag`, cujo padrão é `#InaêResponde`. O texto original
permanece em `Comment`; a hashtag é retirada do texto persistido em `Question`.
Um filtro determinístico rejeita perguntas contextuais sem assunto explícito,
evitando custo de embedding e vídeos baseados em frases como “Será que é IA?”.

O ciclo automático de Shorts inicia desativado. Quando ativado, executa
importação, análise, agrupamento, fila e avanço do pipeline. A publicação
automática ainda depende de `AutoPublish`, conexão válida e escopo de upload.

## Fila editorial automática

A rota `/app/editorial-queue` recebe lotes com uma pergunta por linha. Cada
pergunta preserva personagem, prioridade e um dos três formatos:
`YouTubeShort`, `Standard` ou `LongForm`. O cadastro apenas persiste o item como
`Analyzing`; normalização, embedding, criação do projeto, mídia, render e
publicação permanecem no worker.

Antes de aceitar um item, a aplicação faz comparação textual normalizada com
todas as perguntas e projetos existentes. No worker, o embedding faz a segunda
barreira semântica contra perguntas dos demais pipelines. Uma correspondência
fica em `Duplicate` e nunca é reservada para produção.

`GeneratedVideo.Source` separa a fila editorial dos fluxos de comentários e
ideias manuais. `GeneratedVideo.Kind` conserva o formato escolhido até a criação
do projeto. O scheduler reserva no máximo
`EditorialQueue:MaxPublicationsPerDay` itens por dia e aplica o mesmo teto aos
uploads automáticos, inclusive quando existe backlog de dias anteriores.
Publicação requer `EditorialQueue:AutoPublish`, conexão válida com o YouTube e
escopo de upload. A automação começa desativada.

## Rastreamento de custos

O rastreamento envolve:

1. criar uso com status `Started` antes da chamada;
2. capturar request/task ID e unidades retornadas;
3. resolver uma versão de preço por provider, modelo, operação, resolução,
   áudio e instante;
4. calcular custo estimado, marginal e/ou alocado;
5. registrar conclusão, falha ou cancelamento.

Os preços públicos usados pelos modelos integrados foram semeados por migration
e possuem vigência e URL de origem. Métricas ou preços ausentes produzem custo
desconhecido, nunca zero implícito. Reconciliação com fatura externa possui
contrato, mas não implementação.

## Storage

`LocalFileStorage` confina caminhos ao `AssetStorage:RootPath`. Web e worker
precisam enxergar o mesmo diretório.

Estrutura principal:

```text
data/assets/
  projects/{projectId}/
    scenes/{sceneId}/
      narration.wav ou narration.mp3
      alignment.json
      subtitle.srt
      source.json
      visual.png ou visual.mp4
      stock-{provider}-{assetId}.mp4 ou .jpg
    thumbnail/
    output/final.mp4
data/keys/
```

Os nomes exatos de thumbnail são definidos pelo serviço de storage; caminhos
persistidos no banco são relativos.

## Interface e atualização

O workspace mantém uma conexão SSE nativa com
`/api/projects/{projectId}/events`. Triggers transacionais nas tabelas do
agregado publicam o ID do projeto com `pg_notify` depois do commit. O processo
web mantém uma única conexão `LISTEN`, distribui a mudança apenas para os
navegadores inscritos naquele projeto e envia heartbeat enquanto o stream
estiver ocioso.

Ao receber o evento, `site.js` dispara o evento local `refresh` do HTMX para
buscar a partial atualizada. Rajadas são coalescidas no servidor e no
navegador. O `EventSource` reconecta automaticamente; quando o listener do
PostgreSQL reconecta, os projetos com assinantes ativos fazem uma
ressincronização.

Antes de substituir o workspace, `site.js` captura a posição horizontal da
timeline e a restaura depois do swap. Se o usuário estava no final, continua no
final mesmo com novos cards. O polling periódico foi removido do workspace.

Edições ocorrem dentro do card. A UI também apresenta:

- motivo pelo qual render está bloqueado;
- orientação para cenas em revisão;
- thumbnails de YouTube e Instagram;
- conta/canal que receberá o upload;
- retry de upload após falha;
- confirmação antes de excluir projeto.

## Área pública, sessão administrativa e indexação

A raiz `/` é institucional. Privacidade, termos e suporte também são Razor
Pages anônimas e compartilham `_PublicLayout`. A tela original de criação foi
preservada em `/app` e usa o layout operacional.

Uma fallback authorization policy exige Cookie Authentication em toda rota que
não declare explicitamente acesso anônimo. Isso protege Razor Pages, Minimal
APIs e SSE. O middleware de mídia exige a mesma sessão antes de servir
`/media`, mesmo sendo conteúdo estático. A exceção técnica é o callback OAuth
do Google, protegido por `state` temporário e nonce.

O administrador único vem de `AdminAuth`; o hash PBKDF2 é verificado sem banco
de usuários. Login possui rate limit, erro genérico e retorno apenas para URL
local. POST, PUT, PATCH e DELETE validam antiforgery, e o JavaScript acrescenta
o token às ações HTMX. Cookies são `HttpOnly`, `SameSite` e `Secure` no ambiente
HTTPS.

`robots.txt` bloqueia os prefixos operacionais e o sitemap lista somente as
quatro páginas institucionais. Páginas internas e login recebem `noindex` por
meta tag e header.

## Segurança e confiabilidade

- Segredos permanecem somente no backend e fora do Git.
- Chamadas HTTP respeitam cancelamento e retry apenas para condições
  transitórias.
- Argumentos do FFmpeg usam `ProcessStartInfo.ArgumentList`.
- Migrations preservam dados existentes.
- A recuperação periódica encerra jobs abandonados.
- Testes automatizados usam Fakes e handlers controlados.
- O sistema possui sessão para um único administrador externo; não há cadastro,
  perfis, Identity ou autenticação multiusuário.

## Pontos em aberto

As decisões arquiteturais ainda não tomadas estão em `ROADMAP.md`. Em
particular, não há definição de hospedagem de produção, autenticação multiusuário,
storage em nuvem, reconciliação automática com faturas ou publicação em redes
além do YouTube.
