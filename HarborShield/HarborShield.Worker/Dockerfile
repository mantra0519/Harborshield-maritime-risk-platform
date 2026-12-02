
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
RUN apt-get update && apt-get install -y --no-install-recommends libgomp1 libgssapi-krb5-2 && rm -rf /var/lib/apt/lists/*

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["HarborShield.Worker/HarborShield.Worker.csproj", "HarborShield.Worker/"]
COPY ["HarborShield.Application/HarborShield.Application.csproj", "HarborShield.Application/"]
COPY ["HarborShield.Domain/HarborShield.Domain.csproj", "HarborShield.Domain/"]
COPY ["HarborShield.Infrastructure/HarborShield.Infrastructure.csproj", "HarborShield.Infrastructure/"]
COPY ["HarborShield.RiskCopilot/HarborShield.RiskCopilot.csproj", "HarborShield.RiskCopilot/"]
COPY ["HarborShield.Contracts/HarborShield.Contracts.csproj", "HarborShield.Contracts/"]
COPY ["HarborShield.ServiceDefaults/HarborShield.ServiceDefaults.csproj", "HarborShield.ServiceDefaults/"]
RUN dotnet restore "HarborShield.Worker/HarborShield.Worker.csproj" -r linux-x64
COPY . .
RUN dotnet publish "HarborShield.Worker/HarborShield.Worker.csproj" -c $BUILD_CONFIGURATION -r linux-x64 --self-contained false --no-restore -o /app/publish /p:UseAppHost=false
RUN find /app/publish/runtimes -mindepth 1 -maxdepth 1 ! -name linux-x64 -exec rm -rf {} +

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "HarborShield.Worker.dll"]
