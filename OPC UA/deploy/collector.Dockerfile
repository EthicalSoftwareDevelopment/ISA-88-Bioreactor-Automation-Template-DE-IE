# Collector image (OPC UA acquisition + historian write + live-state publish)
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY ["src/Bioreactor.Core/Bioreactor.Core.csproj", "src/Bioreactor.Core/"]
COPY ["src/BioreactorOpcUaClient/BioreactorOpcUaClient.csproj", "src/BioreactorOpcUaClient/"]
RUN dotnet restore "src/BioreactorOpcUaClient/BioreactorOpcUaClient.csproj"
COPY src/ src/
RUN dotnet publish "src/BioreactorOpcUaClient/BioreactorOpcUaClient.csproj" -c Release -o /app

FROM mcr.microsoft.com/dotnet/runtime:8.0 AS runtime
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "BioreactorOpcUaClient.dll"]
