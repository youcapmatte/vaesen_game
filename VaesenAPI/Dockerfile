# Vaesen.Api for the deployed test environment (Infra/). Build context: this folder (VaesenAPI).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first, so the layer is reused until a project file changes.
COPY Framework/Vaesen.Framework.Core/Vaesen.Framework.Core.csproj Framework/Vaesen.Framework.Core/
COPY Framework/Vaesen.Framework.Common/Vaesen.Framework.Common.csproj Framework/Vaesen.Framework.Common/
COPY Framework/Vaesen.Framework.GameLift/Vaesen.Framework.GameLift.csproj Framework/Vaesen.Framework.GameLift/
COPY Framework/Vaesen.Framework.Voice/Vaesen.Framework.Voice.csproj Framework/Vaesen.Framework.Voice/
COPY Framework/Vaesen.Framework.Mystery/Vaesen.Framework.Mystery.csproj Framework/Vaesen.Framework.Mystery/
COPY Api/Vaesen.Api/Vaesen.Api.csproj Api/Vaesen.Api/
RUN dotnet restore Api/Vaesen.Api/Vaesen.Api.csproj

COPY Framework/ Framework/
COPY Api/ Api/
RUN dotnet publish Api/Vaesen.Api/Vaesen.Api.csproj -c Release -o /app --no-restore \
    # Settings for a developer's PC (AWS profile, local LiveKit, the repo's signing key): the deployed API gets its
    # settings from appsettings.json and the environment only.
    && rm -f /app/appsettings.Development.json

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# The cases that can be played (the Gruvbo case), where the file store looks: .data/cases under the working directory.
# Kept in Api/Vaesen.Api/Cases: a developer's own .data is not in git. What a guild does in a case is in the database.
COPY --from=build /src/Api/Vaesen.Api/Cases/ .data/cases/
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Vaesen.Api.dll"]
