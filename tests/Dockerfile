FROM mcr.microsoft.com/dotnet/sdk:9.0
RUN apt-get update \
    && apt-get install -y --no-install-recommends ffmpeg fonts-dejavu-core \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /src
COPY . .
RUN dotnet restore tests/VideoMaker.Tests.csproj
ENTRYPOINT ["dotnet", "test", "tests/VideoMaker.Tests.csproj", "-c", "Release", "--no-restore"]
