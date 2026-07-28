# Contribuindo

Guia para desenvolver o AI Video Factory preservando sua arquitetura e suas
decisões.

## Pré-requisitos

O caminho recomendado usa:

- Docker Desktop;
- Git;
- PowerShell ou terminal equivalente.

Para execução sem Docker também são necessários:

- .NET 9 SDK;
- PostgreSQL com pgvector;
- FFmpeg no `PATH` ou em `Ffmpeg:ExecutablePath`.

## Preparação

Copie `.env.example` para `.env` e preencha apenas os providers que serão
usados. `.env` é ignorado pelo Git.

```powershell
Copy-Item .env.example .env
docker compose up --build
```

A aplicação fica em `http://localhost:8080`.

Nunca adicione ao repositório:

- `.env`;
- API keys;
- access/refresh tokens;
- arquivos de service account;
- chaves do Data Protection;
- mídia gerada em `data/`.

## Fluxo de alteração

1. Leia `AGENTS.md`, `ARCHITECTURE.md`, `DECISIONS.md` e `ROADMAP.md`.
2. Verifique `git status` e preserve alterações existentes não relacionadas.
3. Localize o contrato no domínio e a implementação temática na
   infraestrutura.
4. Faça a menor alteração coerente com a arquitetura atual.
5. Adicione ou atualize testes sem chamar serviços externos reais.
6. Execute build, testes e `git diff --check`.
7. Atualize a documentação afetada.

Não há convenção de branch ou formato de commit definida neste projeto; não
introduza uma política sem decisão explícita.

## Estilo de código

- Target: `net9.0`.
- Nullable reference types habilitados.
- Warnings são erros.
- Use nomes claros e o estilo já presente no arquivo.
- Passe `CancellationToken` por todo fluxo assíncrono.
- Use `IOptions<T>` para configuração.
- Use `HttpClient` criado pela injeção de dependência.
- Produza mensagens de erro seguras e acionáveis.
- Não registre segredos, prompts completos, Base64 ou tokens.
- Preserve o tipo específico `ProviderException` para distinguir falha
  transitória de permanente.

## Onde colocar código

### Domínio

Adicione a `domain/` apenas entidades, enums, requests/resultados e interfaces
compartilhadas. Evite lógica dependente de HTTP, EF Core, filesystem ou UI.

### Infraestrutura

Escolha a pasta temática apropriada:

```text
infrastructure/
  Characters/
  Configuration/
  Costs/
  DB/
  DependencyInjection/
  Media/
  Pipeline/
  Providers/
  Realtime/
  Shorts/
  Storage/
```

Providers ficam em subpastas por capacidade. Utilitários HTTP comuns ficam em
`Providers/Common`.

### Web

Razor Pages e partials ficam em `web/Pages`. Endpoints de projeto/cena ficam em
`ApiEndpoints.cs`; o OAuth do YouTube fica isolado em
`YouTubeOAuthEndpoints.cs`.

O workspace recebe eventos SSE por `ProjectEventEndpoints.cs` e usa HTMX para
buscar a partial atualizada. A propagação entre worker e web usa os triggers e
o listener PostgreSQL de `infrastructure/Realtime`. Alterações em swaps ou na
timeline devem preservar a posição horizontal implementada em
`web/wwwroot/js/site.js`.

### Worker

O worker processa jobs duráveis. Não mova geração ou renderização longa para a
requisição HTTP. Respeite limites de concorrência por tipo de trabalho.

## Adicionando um provider

1. Implemente a interface existente no domínio.
2. Crie opções somente para dados necessários.
3. Registre `HttpClient` e seleção em
   `infrastructure/DependencyInjection/ServiceRegistration.cs`.
4. Valide credenciais apenas quando o provider estiver ativo.
5. Use timeout, cancelamento e retry somente para condições transitórias.
6. Baixe e valide mídia antes de persistir o asset.
7. Inicie o rastreamento de custo antes de uma chamada paga.
8. Adicione preço versionado somente quando houver uma fonte pública
   verificável.
9. Escreva testes com handler HTTP controlado.
10. Atualize README, arquitetura e decisões quando aplicável.

Não remova Fakes nem providers inativos apenas porque o padrão mudou.

## Banco de dados

Qualquer mudança persistida exige migration:

```powershell
dotnet tool restore
dotnet tool run dotnet-ef migrations add NomeDaMigration `
  --project infrastructure/VideoMaker.Infrastructure.csproj `
  --startup-project web/VideoMaker.Web.csproj `
  --output-dir DB/Migrations
```

Revise a migration e o snapshot. Depois aplique:

```powershell
dotnet tool run dotnet-ef database update `
  --project infrastructure/VideoMaker.Infrastructure.csproj `
  --startup-project web/VideoMaker.Web.csproj
```

Regras:

- preserve dados existentes;
- não use `EnsureCreated`;
- índices e constraints devem refletir a idempotência esperada;
- preços históricos recebem nova vigência, não update destrutivo;
- migrations de seed precisam ser determinísticas.

## Testes

Build básico:

```powershell
dotnet restore VideoMaker.slnx
dotnet build VideoMaker.slnx -c Release --no-restore
```

Testes locais:

```powershell
dotnet test tests/VideoMaker.Tests.csproj --no-restore `
  --logger "console;verbosity=minimal"
```

Alguns testes de mídia falham em máquinas sem FFmpeg. A suíte completa de
referência é:

```powershell
docker build -f tests/Dockerfile -t videomaker-tests .
docker run --rm videomaker-tests
```

Antes de concluir:

```powershell
git diff --check
git status --short
```

### Política de testes externos

Testes automatizados nunca usam credenciais reais nem chamam APIs pagas. Use:

- providers Fake;
- `HttpMessageHandler` controlado;
- EF Core InMemory quando suficiente;
- arquivos temporários isolados;
- Docker para FFmpeg.

Um teste manual contra provider real deve ser uma ação consciente do operador,
fora da suíte, com quota e custo monitorados.

## Frontend

- Mantenha ações HTMX idempotentes quando possível.
- Use `hx-disabled-elt` para impedir duplo envio.
- Retorne erros estruturados que `site.js` possa exibir.
- Preserve scroll e estado visual durante atualizações SSE.
- Não reintroduza polling no workspace; mantenha heartbeat, reconexão e
  coalescência do stream.
- Mantenha editores dentro dos limites do card.
- Explique estados como `NeedsReview` e render bloqueado.
- Exija confirmação para ações destrutivas.
- Mostre claramente a conta do YouTube que receberá a publicação.

### Autenticação e páginas públicas

- Ao criar uma rota anônima, declare-a explicitamente e confirme que ela não
  expõe dados operacionais.
- Não desative a fallback policy para facilitar testes. Use uma sessão
  administrativa ou um teste isolado.
- Todo formulário ou endpoint mutável precisa validar antiforgery. HTMX usa o
  token publicado no layout autenticado.
- Teste retorno de login somente com URL local e mantenha a mensagem de
  credencial inválida genérica.
- Não adicione rotas internas ao sitemap nem remova `noindex` de `/login` ou
  da área privada.
- Para localhost HTTP, `AdminAuth__RequireSecureCookie=false` é aceitável. Não
  leve esse valor para produção.

## Assets e licenças

- Fontes e músicas versionadas precisam conservar arquivo ou nota de licença.
- Mídia de Pexels/Pixabay deve manter metadados de origem.
- Não grave URL temporária de download como única referência.
- Preserve os comprovantes das músicas em `assets/music`.

## Atualização da documentação

| Mudança | Documento |
| --- | --- |
| Componente, dependência ou fluxo | `ARCHITECTURE.md` |
| Escolha durável e suas consequências | `DECISIONS.md` |
| Item explicitamente planejado ou aberto | `ROADMAP.md` |
| Regra para agentes | `AGENTS.md` |
| Setup, comandos ou configuração do operador | `README.md` |
| Processo de desenvolvimento | `CONTRIBUTING.md` |

## Pontos em aberto

Não resolva por suposição os itens de `ROADMAP.md`. Em especial, hospedagem,
autenticação geral, storage em nuvem, reconciliação de faturas, publicação em
outras redes e provider visual futuro exigem decisão explícita.
