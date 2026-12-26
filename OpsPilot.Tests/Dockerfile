FROM mcr.microsoft.com/dotnet/sdk:10.0
WORKDIR /src
COPY OpsPilot.slnx .
COPY OpsPilot.Domain/ OpsPilot.Domain/
COPY OpsPilot.Application/ OpsPilot.Application/
COPY OpsPilot.Infrastructure/ OpsPilot.Infrastructure/
COPY OpsPilot.API/ OpsPilot.API/
COPY OpsPilot.Simulator/ OpsPilot.Simulator/
COPY OpsPilot.Tests/ OpsPilot.Tests/
RUN dotnet build OpsPilot.slnx -c Release -m:1
ENTRYPOINT ["dotnet", "test", "OpsPilot.Tests", "-c", "Release", "--no-build", "-m:1"]
