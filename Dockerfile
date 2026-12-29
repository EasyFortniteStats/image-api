# syntax=docker/dockerfile:1.29

# Match the web project's TargetFramework in both stages.
ARG DOTNET_VERSION=11.0
FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION} AS base
RUN apt-get update && apt-get install -y --no-install-recommends \
    libfontconfig1 libturbojpeg0-dev fonts-noto-core fonts-noto-cjk fonts-noto-color-emoji fonts-dejavu-core \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=80
EXPOSE 80
EXPOSE 443

FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION} AS publish
WORKDIR /src
COPY ["EasyFortniteStats-ImageApi.csproj", "./"]
RUN dotnet restore "EasyFortniteStats-ImageApi.csproj"
COPY --exclude=Assets . .
RUN dotnet publish "EasyFortniteStats-ImageApi.csproj" -c Release --no-restore -o /app/publish

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
# Keep runtime assets reusable across code-only changes.
COPY --link Assets ./Assets
ENTRYPOINT ["dotnet", "EasyFortniteStats-ImageApi.dll"]
