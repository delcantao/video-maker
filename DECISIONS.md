# Decisões do projeto

Registro das decisões duráveis já tomadas no AI Video Factory. Novas decisões
devem ser acrescentadas sem reescrever o contexto histórico das anteriores.

## D-001 — Web e worker separados com fila persistida

**Status:** aceita.

O site recebe comandos, persiste `ProjectJobs` e retorna rapidamente. Um worker
separado executa chamadas externas, geração de mídia e FFmpeg. A fila fica no
PostgreSQL para sobreviver a reinícios, interrupções e hibernação.

**Consequências:** eventos SSE acompanham o progresso; jobs possuem tentativas,
backoff e recuperação de abandono; web e worker compartilham banco e storage.

## D-002 — Monólito modular em cinco projetos .NET

**Status:** aceita.

A solução usa `domain`, `infrastructure`, `web`, `workers` e `tests`.
Implementações de infraestrutura são organizadas por tema, e não como classes
soltas na raiz.

**Consequências:** contratos ficam no domínio; integração e orquestração ficam
na infraestrutura; UI e execução de background permanecem separadas.

## D-003 — Providers substituíveis por capacidade

**Status:** aceita.

Texto, voz, vídeo, imagem, thumbnail, embedding, comentários e publicação usam
interfaces simples e seleção por configuração. Providers Fake permanecem
disponíveis.

**Consequências:** trocar o padrão não remove integrações anteriores. Chaves só
são obrigatórias para o provider ativo. Testes podem executar sem custo.

## D-004 — Mídia real é o padrão visual atual

**Status:** aceita.

Para reduzir custo, cenas visuais usam por padrão bancos de mídia real. Pexels
tem prioridade e Pixabay é fallback. Google Veo e Vidu Q2 foram mantidos para
uso futuro.

**Consequências:** mídia é baixada e validada; origem e licença são preservadas;
modo real não pode cair silenciosamente em `fake-image`.

## D-005 — Roteiro educativo estruturado e factual

**Status:** aceita.

O roteiro deve responder à pergunta, ter começo, desenvolvimento e encerramento
sem rótulos, soar natural em voz alta e respeitar a duração. Não pode inventar
fatos nem usar Markdown. A resposta do provider segue JSON Schema estrito.

**Consequências:** o prompt separa regras gerais, estrutura narrativa,
identidade do personagem e restrições de factualidade/formato.

## D-006 — Personagem narrador persistido por snapshot

**Status:** aceita.

Cada projeto é associado a um personagem. Nome, prompt de sistema, provider e
voz são copiados para o projeto no início do pipeline. Inaê é o personagem
padrão cadastrado.

**Consequências:** mudar o cadastro futuro não altera a identidade de projetos
já gerados; ideias manuais e Shorts também escolhem personagem.

## D-007 — Planejamento de cenas configurável

**Status:** aceita.

Duração total, quantidade e limites por cena são configuráveis e validados como
uma combinação possível. A geração retorna exatamente a quantidade pedida.

**Consequências:** a duração real do áudio prevalece para evitar corte. Cenas
com visual curto demais entram em `NeedsReview` e bloqueiam render até revisão.
Sugestões de duração para Shorts são limitadas automaticamente à capacidade das
cenas; com seis cenas de 5–9 segundos, o intervalo é 30–54 segundos.

## D-008 — Regeneração invalida apenas o necessário

**Status:** aceita.

Editar narração invalida áudio, alinhamento e legenda. Editar apenas o prompt
invalida apenas o visual. Áudio e visual podem ser regenerados separadamente.

**Consequências:** o usuário não paga nem espera por etapas que continuam
válidas.

## D-009 — Transição, movimento e música no render local

**Status:** aceita.

FFmpeg aplica fade padrão de 0,25 segundo, zoom suave em imagens, fade nas
extremidades e música de fundo. Duas faixas lo-fi do Pixabay são alternadas em
rodízio, com volume de 12% e ducking.

**Consequências:** narrações não são sobrepostas. A música é repetida/cortada na
duração final e existe fallback ambiente sintético.

Legendas sobrepostas são uma opção por projeto e ficam desativadas por padrão,
inclusive em Shorts. O SRT continua sendo produzido e preservado mesmo quando
não é queimado no MP4.

## D-010 — Compatibilidade específica do ElevenLabs

**Status:** aceita.

O pipeline pode fornecer contexto anterior e seguinte, mas
`previous_text`/`next_text` não são enviados ao modelo `eleven_v3`, que não
oferece suporte a esses campos.

**Consequências:** a adaptação fica encapsulada no provider e não no pipeline.

## D-011 — Thumbnail em duas etapas e composição local

**Status:** aceita; geração textual atualizada por D-024.

A IA gera somente um fundo contextual sem texto. Um provider de texto separado
gera uma pergunta curta e palavras de destaque. ImageSharp compõe o texto
programaticamente.

**Consequências:** tipografia, quebra, margens, contorno, sombra e destaque são
determinísticos. A fonte display é configurável; Bebas Neue é o padrão.
`gpt-5-nano` é o modelo padrão do brief, independente do modelo do roteiro. O
fundo varia cores conforme o tema e reserva contraste no centro; a pergunta
busca despertar interesse sem recorrer a clickbait enganoso.

O uso histórico de um provider separado para o texto foi substituído por
D-024. A geração de fundo e a composição local permanecem válidas.

## D-012 — Formatos independentes de thumbnail

**Status:** aceita.

YouTube recebe 1280×720. Instagram recebe uma capa separada 4:5 de 1080×1350.
Uma não substitui a outra.

**Consequências:** caminhos, perguntas e metadados de provider/modelo são
persistidos separadamente.

## D-013 — OAuth do YouTube no backend

**Status:** aceita; privacidade atualizada pela D-028.

O sistema usa OAuth de aplicação Web, upload recomeçável e tokens protegidos por
Data Protection. A interface mostra qual canal está conectado. A privacidade
começou como `private` e passou a `public` na D-028.

**Consequências:** Client ID/secret ficam no ambiente; chaves de proteção ficam
em volume persistente; produção exige HTTPS e redirect URI correspondente.

## D-014 — Permissões do YouTube são independentes

**Status:** aceita.

`youtube.upload` autoriza envio, `youtube.readonly` identifica o canal e
`youtube.force-ssl` lê comentários. Falta de permissão de comentários não
significa falha de upload.

**Consequências:** o ciclo automático pula silenciosamente a importação quando
falta o escopo específico. Upload e autopublicação verificam somente a
permissão de envio.

## D-015 — Retry de YouTube não exige novo render

**Status:** aceita.

Uma falha de publicação pode ser tentada novamente usando o MP4 existente. Se o
YouTube já aceitou o vídeo e só a thumbnail falhou, o ID persistido é
reutilizado.

**Consequências:** a UI oferece retry e o fluxo evita nova renderização e
uploads duplicados.

## D-016 — Exclusão de projeto exige confirmação

**Status:** aceita.

A interface oferece exclusão de projeto com confirmação explícita, incluindo o
aviso de que cenas e arquivos gerados serão removidos.

## D-017 — Shorts reutilizam o pipeline principal

**Status:** aceita.

Comentários do próprio canal podem virar perguntas, embeddings, clusters e
Shorts 9:16. O Short reutiliza personagem, roteiro, áudio, mídia, thumbnail,
render e upload já existentes.

**Consequências:** pgvector faz parte do PostgreSQL; há limite diário; a
automação inicia desativada para não consumir quota nem publicar sem revisão
operacional.

## D-018 — Ideias manuais entram no mesmo funil

**Status:** aceita.

Uma pergunta, assunto ou frase curta pode ser normalizada por um modelo barato,
comparada semanticamente e aprovada para o scheduler. Ideias podem ser editadas
e reanalisadas.

**Consequências:** duplicidades entram em revisão e permitem adicionar mesmo
assim, substituir item não iniciado ou gerar abordagem diferente. Falhas de
análise ficam recuperáveis.

## D-019 — Custos são medidos por chamada

**Status:** aceita.

Cada chamada potencialmente paga é registrada antes de acontecer. Tokens,
créditos, segundos, resolução, áudio, tentativas e IDs externos alimentam
calculadoras específicas por provider.

**Consequências:** regenerações e falhas continuam visíveis; prompts, respostas
e segredos não são armazenados nessa telemetria.

## D-020 — Preços são públicos, versionados e temporais

**Status:** aceita.

`ApiPrices` contém os preços públicos dos modelos integrados, com vigência,
unidade, fonte e notas. Custo ausente é desconhecido, não zero.

**Consequências:** uma mudança de preço cria nova versão; valores históricos
não são sobrescritos. A estimativa local não substitui a fatura do provider.

## D-021 — HTMX preserva o contexto do usuário

**Status:** aceita; mecanismo de disparo atualizado por D-023.

O workspace usa swaps HTMX e a posição horizontal da timeline é capturada e
restaurada. O editor de cena precisa permanecer contido no card. O polling que
originalmente disparava os swaps foi substituído por SSE.

**Consequências:** atualizações automáticas não devolvem o usuário ao primeiro
card nem impedem o acesso às cenas finais.

## D-022 — Testes nunca chamam APIs pagas

**Status:** aceita.

Testes usam Fakes, handlers HTTP controlados e banco em memória. FFmpeg é
validado no Docker.

**Consequências:** a suíte é repetível e não depende de credenciais, quota,
internet ou cobrança.

## D-023 — Atualizações do workspace usam SSE

**Status:** aceita.

O navegador mantém um `EventSource` por workspace. Alterações confirmadas em
projeto, roteiro, cenas, assets, jobs e custos disparam `NOTIFY` no PostgreSQL;
o web recebe por `LISTEN` e publica o evento SSE somente aos clientes daquele
projeto. HTMX continua responsável pela partial e pelas ações.

**Consequências:** o polling periódico do workspace foi removido; web e worker
não precisam compartilhar memória; eventos só são publicados após commit; a
conexão possui heartbeat, reconexão automática, ressincronização e
coalescência. WebSocket/SignalR não é necessário para esse fluxo unidirecional.

## D-024 — O título definitivo nasce junto com o roteiro

**Status:** aceita.

A resposta estruturada do provider principal de roteiro gera também um título
curto, específico e forte. Esse valor é persistido em `Script.Title` e
reutilizado diretamente no projeto, no YouTube e na composição das thumbnails.

**Consequências:** não existe uma segunda chamada a um modelo de texto barato
para criar ou regenerar o título. Regenerar uma thumbnail usa o título já salvo
e chama somente o provider de fundo, além da composição local. Projetos
existentes continuam compatíveis porque já possuem o título do roteiro
persistido; se ele estiver vazio, a pergunta original é o fallback.

## D-025 — Regenerar visual evita repetição e prioriza o áudio

**Status:** aceita.

Ao regenerar stock media, o asset visual atual da cena é excluído. Vídeos
curtos demais para cobrir o áudio dentro da tolerância de 1,5 segundo não são
selecionados; entre os candidatos válidos, vence a duração mais próxima.

**Consequências:** o cache de buscas continua ativo, mas não força a repetição
do mesmo asset. A seleção tenta até 30 resultados por provider e passa do
Pexels para o Pixabay quando necessário. O caminho recomendado para
`NeedsReview` passa a ser regenerar somente o visual, evitando uma nova chamada
de voz; editar e regenerar o áudio fica como último recurso.

## D-026 — Similaridade de Shorts é ordenada no pgvector

**Status:** aceita.

A deduplicação de comentários ordena entidades por `CosineDistance` antes de
projetar o candidato mais próximo. Essa forma é traduzida pelo Npgsql/pgvector
para o operador `<=>`; o cálculo em memória existe somente para testes.

**Consequências:** o ciclo completo não transfere todos os embeddings para a
aplicação e não depende de uma projeção que o EF não consegue traduzir. Erros
individuais continuam visíveis, mas a mensagem persistida é truncada aos 500
caracteres de `Comments.RejectionReason`, evitando que o próprio registro da
falha derrube o ciclo.

## D-027 — Comentários de Shorts exigem hashtag e assunto explícito

**Status:** aceita.

Somente comentários que contenham a hashtag configurada em
`Shorts:RequiredHashtag` são elegíveis para virar Short; o padrão é
`#InaêResponde`. Antes do embedding, a hashtag é removida e a pergunta precisa
continuar compreensível sem depender do vídeo ou de outra referência externa.

**Consequências:** comentários sem a hashtag e perguntas vagas como “Será que é
IA?” são rejeitados antes de qualquer chamada paga. O comentário original fica
preservado, enquanto `Question`, embeddings, agrupamentos e prompts usam o texto
limpo. O CTA gerado informa a hashtag. Perguntas autossuficientes iniciadas por
“Será que”, como “Será que leões vencem tigres?”, continuam válidas.

## D-028 — Publicações declaram IA e usam metadados editoriais curtos

**Status:** aceita.

Uploads novos usam `public` por padrão e enviam
`status.containsSyntheticMedia=true` à YouTube Data API. A mesma resposta
estruturada que gera título e roteiro também produz uma descrição de até 240
caracteres e de três a cinco hashtags relacionadas ao assunto e ao canal.

**Consequências:** não existe uma chamada adicional para metadados. A descrição
final usa o resumo persistido, acrescenta tags canônicas, inclui `#Shorts` no
formato vertical e termina com o CTA fixo de `#InaêResponde`; roteiros antigos
usam gancho e título como fallback. O roteiro integral deixa de ser publicado
na descrição. Projetos de API não auditados ainda podem ser forçados pelo
Google a manter uploads privados, independentemente do valor enviado.

## D-029 — Área institucional pública e administrador único

**Status:** aceita.

A aplicação continua privada e não será um SaaS. A operação existente fica em
`/app` e exige ASP.NET Core Cookie Authentication para um único administrador
configurado externamente. Não há Identity, cadastro, perfis, recuperação de
senha ou banco de usuários. A senha nunca é persistida; somente um hash PBKDF2
é configurado no ambiente.

A raiz passa a ser institucional, junto com política de privacidade, termos e
suporte públicos para a auditoria da YouTube Data API. APIs, SSE e mídia gerada
também ficam protegidos. O callback OAuth do Google é a única exceção interna
anônima e mantém validação de `state` e nonce.

**Consequências:** cookies são `HttpOnly`, `SameSite` e `Secure` em HTTPS;
requisições mutáveis validam antiforgery; login possui rate limit e retorno
local; sitemap lista somente páginas públicas; área interna e login usam
`noindex`. Nome público, domínio, responsável, contato, endereço e credencial
administrativa são configurações, com placeholders no repositório. O operador
precisa preencher os dados reais e usar domínio HTTPS antes da auditoria.

## D-030 — Perfil inicial de cadência rápida

**Status:** aceita.

Novos vídeos normais usam 60 segundos, 12 cenas planejadas entre 3 e 6
segundos, roteiro calculado a 165 palavras por minuto, voz ElevenLabs em
`speed=1.08` e fade de 0,25 segundo. O prompt abre com gancho narrável em 2–3
segundos, favorece frases de 8–16 palavras e reduz introdução, conclusão,
enchimento e pontuação que gere pausas excessivas.

**Consequências:** a cadência fica mais rápida por conteúdo, voz e frequência
visual, sem acelerar o MP4 depois de pronto. A velocidade permanece
configurável entre 0.7 e 1.2. Shorts conservam seis cenas de 5–9 segundos.
Planejamento e duração são copiados para cada projeto ao criá-lo; projetos
existentes não mudam retroativamente. Os defaults de web, worker, Compose e
exemplo de ambiente passam a ser iguais.

## D-031 — Stock video permanece prioritário e imagens de fallback são animadas

**Status:** aceita.

Cenas `stock_video` continuam buscando vídeos reais no Pexels e Pixabay. Somente
quando nenhum vídeo compatível existir e a busca retornar uma imagem, o worker
tenta animá-la com Vidu Q2 image-to-video. A imagem estática permanece como
fallback final quando a chave não estiver configurada, a narração exceder dez
segundos, o orçamento do projeto estiver esgotado ou a chamada falhar.
Diagramas e títulos permanecem estáticos.

**Consequências:** ativar a animação não troca o provider visual padrão nem
substitui stock videos já encontrados. Chamadas pagas ocorrem apenas no fallback
de imagem elegível e continuam rastreadas em `VideoApiUsages`. O MP4 guarda os
dados da tarefa Vidu, mas o manifesto conserva a proveniência Pexels/Pixabay e a
regeneração exclui a imagem original para evitar repetição. Áudio e BGM do Vidu
permanecem desligados.

## D-032 — Shorts recebem uma vinheta local de dois segundos

**Status:** aceita.

Todo projeto `YouTubeShort` recebe antes da primeira cena a vinheta vertical
fornecida pelo operador em `assets/video/shorts/intro-2s.mp4`. O FFmpeg compõe
“Inaê Responde” localmente, usando a mesma fonte configurada para thumbnails,
com entrada sincronizada ao pico da explosão, contorno, sombra e saída antes da
narração. O áudio da própria vinheta é preservado em volume configurável.

**Consequências:** a introdução não consome provider de IA, não é aplicada a
vídeos padrão e acrescenta dois segundos ao MP4 final sem alterar o
planejamento ou os limites de duração das seis cenas. O arquivo, texto, tempos
e volume podem ser trocados por configuração.

## D-033 — Vídeos longos usam um perfil isolado e duração derivada do roteiro

**Status:** aceita.

A criação principal passa a oferecer os formatos rápido e longo. O formato
`LongForm` usa `gpt-5.6-sol` por configuração para roteiro e cenas, sem trocar o
modelo econômico dos demais fluxos. Seu prompt não recebe duração ou contagem
de palavras: a resposta cobre o assunto com a profundidade necessária, sem
repetição, e sua extensão define o plano.

Depois do roteiro, a aplicação estima a duração a 165 palavras por minuto e
calcula quantas cenas de 8–12 segundos, preferencialmente 10, formam uma
combinação válida. Não há teto fixo no planejador. O prompt de cenas busca
aproximadamente 75% de stock video e reserva IA, diagramas e títulos para
trechos em que mídia real não seja adequada.

**Consequências:** o tipo, modelo e plano ficam persistidos no projeto; jobs,
revisão, thumbnail, voz, FFmpeg e publicação continuam reutilizando o pipeline
existente. A estratégia híbrida não remove Pexels/Pixabay nem Veo/Vidu. Com o
roteamento separado, `stock_video` permanece prioritário e `ai_video` usa o
provider próprio descrito na D-034. Imagens de fallback de stock ainda podem
usar o animador Vidu dentro do teto da D-037; sem credencial ou fora de seu
limite, a imagem estática com movimento do FFmpeg continua sendo o fallback. O
custo de Sol é versionado em `ApiPrices`.

## D-034 — Stock video e vídeo IA têm rotas independentes

**Status:** aceita.

`stock_video` continua sendo mídia real e consulta Pexels/Pixabay diretamente.
`ai_video` não reutiliza o provider de stock video: primeiro obtém uma
imagem-base coerente pelo provider de imagem e depois envia o arquivo local,
junto com o prompt visual da cena, ao provider image-to-video configurado em
`AiVideoGeneration`.

Quando essa capacidade está habilitada, o planejamento substitui
`ai_image` por uma combinação limitada de `ai_video` e `stock_video`;
`diagram` e `title` continuam estáticos. Quando a capacidade está desabilitada,
`ai_video` e `ai_image` são omitidos do schema e fotografias/ilustrações usam
vídeos prontos do banco público.

O prompt de animação preserva sujeito, ambiente e identidade da imagem, pede
movimento e câmera coerentes e rejeita morphing, textos, logos e elementos
desconectados. A proveniência da imagem-base permanece no manifesto do MP4.

**Consequências:** a configuração de vídeo IA deixa de compartilhar
`AiProviders:Video` com StockMedia. Ausência de credencial ou falha em
`ai_video` fica visível e acionável na cena, sem fallback silencioso para vídeo
real. As animações opcionais de imagens vindas de `stock_video` continuam
podendo conservar a imagem estática quando o Vidu não estiver disponível ou o
orçamento da D-037 estiver esgotado.

## D-035 — Lista editorial usa fila durável e limite próprio de publicação

**Status:** aceita.

O operador pode cadastrar em `/app/editorial-queue` uma lista de perguntas,
escolhendo personagem, prioridade e formato: Short, vídeo curto ou vídeo longo.
O cadastro é rápido e não executa providers; o worker normaliza, gera embedding,
reserva a produção e reutiliza o pipeline principal.

Duplicidades exatas e textualmente semelhantes são bloqueadas contra todas as
perguntas e projetos. A análise em background também compara semanticamente
com os embeddings dos fluxos de comentários, ideias manuais e da própria fila.
Itens semanticamente repetidos ficam marcados como `Duplicate` e não geram
projeto.

**Consequências:** origem e formato são persistidos em `Questions` e
`GeneratedVideos`; o worker mantém os perfis 9:16, 16:9 curto e 16:9 longo
separados. `EditorialQueue:MaxPublicationsPerDay` limita reservas e uploads
automáticos por dia UTC. A automação inicia desativada e só publica quando
`Enabled`, `AutoPublish`, OAuth e permissão de upload estiverem válidos.

## D-036 — Retry do rascunho retoma checkpoints persistidos

**Status:** aceita.

A primeira tentativa de `GenerateDraft` executa roteiro, cenas, thumbnail,
áudio e visual em sequência. Se o próprio job for reagendado por falha
transitória ou desligamento controlado do worker, as tentativas seguintes não
recomeçam o projeto. O pipeline reutiliza roteiro e cenas existentes, valida os
arquivos da thumbnail e dos assets no storage e executa somente as etapas
ausentes.

Uma cena nova é adicionada ao contexto pelo relacionamento do EF Core uma única
vez. O código não adiciona novamente a mesma instância à coleção em memória
depois de `db.Scenes.Add`, pois isso faria os loops de áudio e visual percorrerem
a mesma cena duas vezes antes da próxima consulta ao banco.

**Consequências:** uma falha na última cena não repete chamadas já concluídas
de OpenAI, ElevenLabs, Vidu ou outros providers. Uma ação nova e explícita de
**Gerar tudo novamente** continua criando um novo job e refazendo o conteúdo.
Um registro de asset cujo arquivo desapareceu é considerado incompleto e pode
ser regenerado na retomada.

## D-037 — Vídeo IA possui teto por projeto e excedente usa stock video

**Status:** aceita.

`AiVideoGeneration:MaxVideosPerProject` define o número máximo de novas cenas
geradas por IA em um projeto. O padrão inicial é dois. O provider de texto
recebe essa restrição, mas o pipeline também normaliza a resposta e transforma
qualquer `ai_video` excedente em `stock_video`.

Fotografias e ilustrações não usam mais `ai_image` no planejamento novo: quando
não ocupam uma das vagas de vídeo IA, buscam MP4 pronto no Pexels e depois no
Pixabay. `diagram` e `title` permanecem estáticos. O animador de imagens
encontradas como fallback compartilha o mesmo orçamento e não pode criar
chamadas Vidu adicionais depois que o teto estiver reservado ou consumido.

**Consequências:** um projeto padrão não dispara dezenas de jobs Vidu porque o
modelo classificou muitas cenas como abstratas. Projetos antigos preservam
vídeos IA válidos já pagos, mesmo quando excedem o novo teto, mas suas cenas
pendentes excedentes migram para stock video ao retomar o job. O limite aceita
zero para desabilitar novas animações sem remover os providers existentes.

## D-038 — Google Cloud TTS é alternativa configurável ao ElevenLabs

**Status:** aceita.

`GoogleTTS` implementa o mesmo `ITextToSpeechService` já usado pelo pipeline.
O provider ativo continua selecionado por `AiProviders:Speech:Provider`; Fake e
ElevenLabs permanecem disponíveis. O Google usa Application Default
Credentials com escopo `cloud-platform`, e não reutiliza `ApiKey`.

A síntese síncrona solicita WAV `LINEAR16` e insere marcas SSML antes de cada
palavra. Quando a voz retorna `SSML_MARK`, os timestamps alimentam alinhamento
e SRT. Se uma família não oferecer essas marcas, o adaptador calcula
alinhamento proporcional sobre a duração lida do próprio WAV, sem bloquear o
restante do pipeline.

**Consequências:** `VoiceId` passa a aceitar o nome de voz do Google quando esse
é o provider ativo, e `LanguageCode` deve ser um locale BCP-47 completo. Toda
chamada é registrada como `GoogleTTS`; o custo usa a quantidade estimada de
caracteres faturáveis e preços versionados por família de voz em `ApiPrices`.
Credenciais, habilitação da API, faturamento e quotas continuam sendo ações
operacionais do ambiente.

## Pontos em aberto

- As credenciais reais do Vidu Q2 ainda precisam ser fornecidas e a integração
  validada contra a conta real antes de a animação de imagens operar em
  produção.
- A conta do YouTube precisa conceder `youtube.force-ssl` quando a importação
  automática de comentários for desejada; upload não depende disso.
- Não foi decidido quando habilitar `Shorts:Enabled` e se `AutoPublish` deve
  permanecer ativo em cada ambiente.
- Não foi decidido em quais ambientes habilitar `EditorialQueue:Enabled`; o
  limite padrão aceito é de seis publicações diárias quando ativada.
- Não foi escolhido ambiente de produção, autenticação geral, storage em nuvem
  ou política de backup.
- A reconciliação automática com faturas dos providers tem contrato reservado,
  mas não foi solicitada nem implementada.

O inventário completo de itens abertos e do que está fora do compromisso atual
fica em `ROADMAP.md`.
