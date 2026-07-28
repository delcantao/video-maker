# Roadmap e pontos em aberto

Este arquivo diferencia o que já foi entregue, o que exige uma ação operacional
e o que ainda não foi decidido. Possibilidades não são compromissos.

## Estado atual entregue

### Pipeline principal

- Projeto editável por cenas a partir de uma pergunta.
- Roteiro educativo estruturado, planejamento de cenas e personagem narrador.
- Geração/regeneração independente de áudio e visual.
- Alinhamento, SRT, revisão de duração e bloqueio de render explicável.
- Render FFmpeg com transições, movimento e música lo-fi com ducking.
- Recuperação de jobs interrompidos.

### Providers

- Fake para execução local e testes.
- OpenAI para roteiro, cenas, normalização, embedding e thumbnails.
- ElevenLabs para voz com timestamps.
- Stock media real com Pexels e Pixabay, download, proveniência, exclusão do
  asset atual na regeneração e seleção por proximidade com a duração do áudio.
- Fallback híbrido que preserva stock videos e anima com Vidu Q2 somente a
  imagem retornada quando não existe vídeo compatível; falhas conservam a
  imagem estática. Imagens reais de cenas `ai_image` usam o mesmo animador,
  enquanto diagramas e títulos continuam estáticos.
- Google Veo 3.1 e Vidu Q2 disponíveis por configuração.

### Thumbnails

- Fundo sem texto gerado por provider abstrato.
- Título gerado junto com o roteiro principal, persistido e reutilizado sem
  segunda chamada de texto.
- Composição programática com fonte configurável.
- Saída YouTube 1280×720.
- Saída Instagram 1080×1350.

### YouTube

- OAuth, renovação de token, canal conectado visível e upload recomeçável.
- Thumbnail personalizada.
- Publicação pública por padrão, declaração de conteúdo sintético e descrição
  curta com hashtags e CTA fixo do canal.
- Exclusão de projeto com confirmação.
- Retry de publicação sem novo render.
- Separação entre permissões de upload, identidade do canal e comentários.

### Ideias e Shorts

- Importação de comentários do próprio canal.
- Seleção por hashtag configurável, rejeição de perguntas contextuais vagas,
  detecção, embedding, deduplicação com distância de cosseno no pgvector,
  clustering e ranking, com falhas individuais isoladas.
- Entrada manual, edição, reanálise, revisão de duplicidade e geração imediata.
- Projeto Short 9:16 reutilizando o pipeline principal.
- Vinheta vertical de dois segundos em todo Short, com “Inaê Responde”
  sincronizado à explosão e composto com a mesma fonte das thumbnails.
- Limite diário e publicação automática configurável.

### Custos

- Uso por chamada, tentativa, cena, provider, modelo e operação.
- Preços públicos versionados para os modelos integrados.
- Custo estimado, marginal, alocado e reconciliado no modelo.
- Custo desconhecido distinguido de zero.

### Interface

- Atualização do workspace por SSE, sem polling periódico no navegador.
- Propagação entre worker e web com `LISTEN/NOTIFY` do PostgreSQL.
- HTMX preservado para ações e substituição da partial, incluindo restauração
  do scroll horizontal.

## Ações operacionais pendentes

Estas ações não exigem nova arquitetura, mas dependem de credenciais ou decisão
do operador:

1. Fornecer a API key do Vidu Q2 para ativar a animação real das imagens de
   fallback e validar a integração contra a conta.
2. Reconectar a conta do YouTube concedendo `youtube.force-ssl` antes de ativar
   importação automática de comentários.
3. Revisar quotas, limites diários e privacidade antes de definir
   `Shorts:Enabled=true`.
4. Decidir por ambiente se `Shorts:AutoPublish` deve publicar automaticamente
   ou parar em `ReadyToPublish`.
5. Manter os preços públicos em `ApiPrices` atualizados quando os providers
   alterarem suas tabelas.
6. Preservar comprovantes de origem/licença das duas músicas do Pixabay para
   eventual contestação de Content ID.

## Pontos em aberto

- Existe contrato para reconciliação de custo com relatórios ou faturas
  oficiais, mas nenhuma implementação foi definida.
- Não existe autenticação multiusuário; a decisão vigente é um único
  administrador configurado externamente.
- O storage é local/volume compartilhado; nenhum backend R2, S3 ou equivalente
  foi escolhido.
- Não há definição de observabilidade externa além dos logs e dados
  persistidos atuais.
- Não foi definida estratégia de backup, retenção ou limpeza de mídia.
- Não foi escolhido ambiente, domínio, HTTPS ou processo de deploy de produção.

## Possibilidades preservadas, sem compromisso

Os itens abaixo foram deliberadamente mantidos possíveis, mas não possuem
prioridade, prazo ou autorização de implementação:

- voltar a usar Google Veo ou Vidu como padrão visual;
- adicionar outros bancos de mídia, como Wikimedia ou NASA;
- publicar diretamente no Instagram ou em outras redes;
- adicionar clonagem de voz pela interface;
- mover assets para storage em nuvem;
- automatizar reconciliação com faturas.

## Critério para adicionar itens

Um item só entra como trabalho planejado quando o usuário decidir explicitamente
o resultado esperado. Até lá, deve permanecer em “pontos em aberto” ou
“possibilidades preservadas”, sem implementação especulativa.
