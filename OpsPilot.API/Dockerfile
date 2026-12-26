FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY OpsPilot.Domain/OpsPilot.Domain.csproj OpsPilot.Domain/
COPY OpsPilot.Application/OpsPilot.Application.csproj OpsPilot.Application/
COPY OpsPilot.Infrastructure/OpsPilot.Infrastructure.csproj OpsPilot.Infrastructure/
COPY OpsPilot.API/OpsPilot.API.csproj OpsPilot.API/
RUN dotnet restore OpsPilot.API/OpsPilot.API.csproj
COPY OpsPilot.Domain/ OpsPilot.Domain/
COPY OpsPilot.Application/ OpsPilot.Application/
COPY OpsPilot.Infrastructure/ OpsPilot.Infrastructure/
COPY OpsPilot.API/ OpsPilot.API/
RUN dotnet publish OpsPilot.API/OpsPilot.API.csproj -c Release -o /out --no-restore -m:1 -p:UseAppHost=false -p:DebugType=None

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/* \
    && install -d -o "$APP_UID" -m 700 /home/app/.aspnet/DataProtection-Keys
COPY --from=build /out/ ./
ENV ASPNETCORE_URLS=https://+:8443
EXPOSE 8443
USER $APP_UID
ENTRYPOINT ["dotnet", "OpsPilot.API.dll"]
