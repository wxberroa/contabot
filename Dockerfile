# syntax=docker/dockerfile:1
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:11.0 AS build
ARG VERSION=0.0.0-dev
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props Contabot.slnx ./
COPY src/Contabot.Domain/*.csproj src/Contabot.Domain/
COPY src/Contabot.Application/*.csproj src/Contabot.Application/
COPY src/Contabot.Infrastructure/*.csproj src/Contabot.Infrastructure/
COPY src/Contabot.Web/*.csproj src/Contabot.Web/
RUN dotnet restore src/Contabot.Web/Contabot.Web.csproj
COPY src/ src/
RUN dotnet publish src/Contabot.Web/Contabot.Web.csproj -c Release -p:Version=$VERSION -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS dotnet

# Imagen final: PostgreSQL 18 con el runtime de .NET y la app, ya configurados.
FROM postgres:18 AS runtime
COPY --from=dotnet /usr/share/dotnet /usr/share/dotnet
RUN ln -s /usr/share/dotnet/dotnet /usr/bin/dotnet \
 && apt-get update && apt-get install -y --no-install-recommends ca-certificates gosu libicu76 \
 && rm -rf /var/lib/apt/lists/* \
 && useradd --system --home /app app && mkdir /app /data
WORKDIR /app
COPY --from=build /app .
COPY docker/entrypoint.sh /usr/local/bin/contabot-entrypoint
ENV DataProtection__KeysPath=/data/keys \
    ASPNETCORE_URLS=http://+:8080 \
    DOTNET_RUNNING_IN_CONTAINER=true
# Datos de la base y claves de cookies en volúmenes: reiniciar o actualizar no pierde nada.
VOLUME /data
EXPOSE 8080
ENTRYPOINT ["contabot-entrypoint"]
