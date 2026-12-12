# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props Contabot.slnx ./
COPY src/Contabot.Domain/*.csproj src/Contabot.Domain/
COPY src/Contabot.Application/*.csproj src/Contabot.Application/
COPY src/Contabot.Infrastructure/*.csproj src/Contabot.Infrastructure/
COPY src/Contabot.Web/*.csproj src/Contabot.Web/
RUN dotnet restore src/Contabot.Web/Contabot.Web.csproj
COPY src/ src/
RUN dotnet publish src/Contabot.Web/Contabot.Web.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
# La imagen ya escucha en 8080. Las claves de cifrado de cookies viven en un volumen (/keys) para que
# reiniciar el contenedor no cierre las sesiones.
ENV DataProtection__KeysPath=/keys
RUN mkdir /keys && chown $APP_UID /keys
VOLUME /keys
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Contabot.Web.dll"]
