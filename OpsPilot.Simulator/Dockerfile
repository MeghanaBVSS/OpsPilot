FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY OpsPilot.Simulator/OpsPilot.Simulator.csproj OpsPilot.Simulator/
RUN dotnet restore OpsPilot.Simulator/OpsPilot.Simulator.csproj
COPY OpsPilot.Simulator/ OpsPilot.Simulator/
RUN dotnet publish OpsPilot.Simulator/OpsPilot.Simulator.csproj -c Release -o /out --no-restore -m:1 -p:UseAppHost=false -p:DebugType=None

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
COPY --from=build /out/ ./
ENV ASPNETCORE_HTTP_PORTS=17001
EXPOSE 17001
USER $APP_UID
ENTRYPOINT ["dotnet", "OpsPilot.Simulator.dll"]
