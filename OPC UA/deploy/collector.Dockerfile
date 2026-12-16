# Collector image (OPC UA acquisition + historian write + live-state publish)
# Build context = repository root.
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY ["Bioreactor.Core/Bioreactor.Core.csproj", "Bioreactor.Core/"]
COPY ["OPC UA/src/BioreactorOpcUaClient/BioreactorOpcUaClient.csproj", "OPC UA/src/BioreactorOpcUaClient/"]
RUN dotnet restore "OPC UA/src/BioreactorOpcUaClient/BioreactorOpcUaClient.csproj"
COPY Bioreactor.Core/ Bioreactor.Core/
COPY ["OPC UA/src/", "OPC UA/src/"]
RUN dotnet publish "OPC UA/src/BioreactorOpcUaClient/BioreactorOpcUaClient.csproj" -c Release -o /app

FROM mcr.microsoft.com/dotnet/runtime:11.0 AS runtime
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "BioreactorOpcUaClient.dll"]

