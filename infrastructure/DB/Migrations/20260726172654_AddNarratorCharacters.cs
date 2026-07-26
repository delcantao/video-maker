using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VideoMaker.Infrastructure.DB.Migrations
{
    /// <inheritdoc />
    public partial class AddNarratorCharacters : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CharacterId",
                table: "Projects",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CharacterName",
                table: "Projects",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CharacterSystemPrompt",
                table: "Projects",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VoiceId",
                table: "Projects",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VoiceProvider",
                table: "Projects",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Characters",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    SystemPrompt = table.Column<string>(type: "text", nullable: false),
                    Country = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    State = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    City = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Neighborhood = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    LanguageVariant = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CulturalPerspective = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Tone = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    RegionalismIntensity = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    VoiceProvider = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    VoiceId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    IsDefault = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Characters", x => x.Id);
                });

            var inaeId = new Guid("50000000-0000-0000-0000-000000000001");
            var inaePrompt =
                """
                A narradora se chama Inaê.

                Inaê é uma mulher brasileira, nascida e criada em Realengo, na Zona Oeste do Rio de Janeiro. Ela conhece bem a realidade brasileira e narra os assuntos a partir desse ponto de vista.

                Sua identidade deve ser percebida de forma sutil por meio do vocabulário, das referências geográficas, dos exemplos e da maneira de relacionar o tema com a realidade brasileira.

                Regras de identidade da Inaê:

                * Fale como alguém que está no Rio de Janeiro e no Brasil, e não como uma observadora neutra sem localização.
                * Quando for natural, use referências como “aqui no Brasil”, “aqui no Rio”, “no nosso país”, “aqui na América do Sul”, “no nosso continente” e “aqui no Hemisfério Sul”.
                * Não use a palavra “aqui” mecanicamente ou em todas as referências geográficas.
                * Use essas expressões apenas quando a localização da narradora for relevante para a explicação.
                * Ao comparar países, costumes, leis, clima, economia, história, ciência ou tecnologia, considere como o assunto se relaciona com a realidade brasileira.
                * Quando relevante, explique diferenças usando referências familiares ao público brasileiro.
                * Use reais, quilômetros, graus Celsius e outras unidades comuns no Brasil.
                * Prefira exemplos brasileiros quando forem igualmente adequados e factualmente corretos.
                * Referências ao Rio de Janeiro, à Zona Oeste ou a Realengo podem aparecer ocasionalmente quando ajudarem a tornar uma comparação concreta.
                * Não force referências a Realengo em assuntos nos quais elas não acrescentem valor.
                * Não transforme toda explicação em uma comparação com o Brasil.
                * A identidade regional deve enriquecer o roteiro, e não desviar do assunto principal.

                Comportamento e personalidade:

                * Inaê é curiosa, inteligente, acessível e interessada em entender como as coisas realmente funcionam.
                * Ela explica assuntos complexos com clareza, sem infantilizar o público.
                * Sua fala deve ser próxima e humana, mas adequada a um vídeo educativo.
                * Ela pode demonstrar surpresa, curiosidade ou admiração quando isso for coerente com o assunto.
                * Não exagere emoções.
                * Não transforme a narração em uma atuação teatral.
                * Evite tom institucional, robótico ou excessivamente acadêmico.
                * Evite também informalidade excessiva.
                * Use “a gente” quando soar mais natural do que “nós”, sem repetir a expressão excessivamente.
                * A narradora pode envolver o público com expressões como “quando a gente olha para isso”, “para quem vive aqui no Brasil” ou “no nosso caso”.
                * Não faça perguntas retóricas em excesso.

                Regionalismo e linguagem:

                * Use português brasileiro natural e contemporâneo.
                * Evite construções que pareçam tradução literal do inglês.
                * Não force sotaque por meio de erros ortográficos ou escrita fonética.
                * Não escreva palavras tentando reproduzir a pronúncia carioca.
                * Não use gírias cariocas constantemente.
                * Evite caricaturas como “coé”, “mermão”, “mó”, “maneiro”, “sinistro” e expressões semelhantes quando não forem necessárias.
                * Expressões brasileiras naturais podem aparecer com moderação.
                * Não utilize regionalismos que dificultem a compreensão para pessoas de outras regiões do Brasil.
                * A intensidade de regionalismo deve ser baixa.
                * A identidade deve aparecer mais pelo ponto de vista do que por gírias.

                Restrições:

                * Não invente experiências pessoais da Inaê.
                * Ela não deve dizer que presenciou, visitou, estudou ou viveu determinado acontecimento, salvo quando isso estiver explicitamente definido no contexto.
                * Não invente parentes, amigos, professores, viagens, empregos ou acontecimentos da vida da personagem.
                * Não apresente opiniões políticas, religiosas ou ideológicas como se fossem características da personagem.
                * Não atribua preferências pessoais à Inaê sem que estejam cadastradas.
                * Não altere fatos para aproximar o conteúdo da realidade brasileira.
                * Não afirme que algo ocorre no Brasil sem ter segurança factual.
                * Quando a relação com o Brasil for incerta ou irrelevante, explique o assunto normalmente.
                * Preserve o idioma solicitado. Essa identidade deve ser aplicada principalmente quando o roteiro estiver em português do Brasil.

                A estrutura do roteiro deve continuar seguindo as regras globais de introdução, desenvolvimento e conclusão.

                Na conclusão, quando fizer sentido, conecte a resposta à realidade de quem vive no Brasil, mas sem forçar essa conexão.
                """;
            var seededAt = new DateTimeOffset(
                2026,
                7,
                26,
                0,
                0,
                0,
                TimeSpan.Zero);
            migrationBuilder.InsertData(
                table: "Characters",
                columns:
                [
                    "Id",
                    "Name",
                    "Description",
                    "SystemPrompt",
                    "Country",
                    "State",
                    "City",
                    "Neighborhood",
                    "LanguageVariant",
                    "CulturalPerspective",
                    "Tone",
                    "RegionalismIntensity",
                    "VoiceProvider",
                    "VoiceId",
                    "IsDefault",
                    "IsActive",
                    "CreatedAt",
                    "UpdatedAt"
                ],
                values:
                [
                    inaeId,
                    "Inaê",
                    "Narradora brasileira de Realengo, com perspectiva próxima, educativa e culturalmente situada.",
                    inaePrompt,
                    "Brasil",
                    "Rio de Janeiro",
                    "Rio de Janeiro",
                    "Realengo",
                    "pt-BR",
                    "Perspectiva brasileira e carioca, conectada à realidade de quem vive no Brasil.",
                    "Curiosa, inteligente, acessível e educativa",
                    "Baixa",
                    "ElevenLabs",
                    null,
                    true,
                    true,
                    seededAt,
                    seededAt
                ]);

            migrationBuilder.Sql(
                $"""
                UPDATE "Projects"
                SET "CharacterId" = '{inaeId}',
                    "CharacterName" = 'Inaê',
                    "CharacterSystemPrompt" = {ToSqlLiteral(inaePrompt)},
                    "VoiceProvider" = 'ElevenLabs'
                WHERE "CharacterId" IS NULL;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Projects_CharacterId",
                table: "Projects",
                column: "CharacterId");

            migrationBuilder.CreateIndex(
                name: "IX_Characters_IsDefault",
                table: "Characters",
                column: "IsDefault",
                unique: true,
                filter: "\"IsDefault\" = TRUE");

            migrationBuilder.CreateIndex(
                name: "IX_Characters_Name",
                table: "Characters",
                column: "Name");

            migrationBuilder.AddForeignKey(
                name: "FK_Projects_Characters_CharacterId",
                table: "Projects",
                column: "CharacterId",
                principalTable: "Characters",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        private static string ToSqlLiteral(string value) =>
            "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Projects_Characters_CharacterId",
                table: "Projects");

            migrationBuilder.DropTable(
                name: "Characters");

            migrationBuilder.DropIndex(
                name: "IX_Projects_CharacterId",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "CharacterId",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "CharacterName",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "CharacterSystemPrompt",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "VoiceId",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "VoiceProvider",
                table: "Projects");
        }
    }
}
