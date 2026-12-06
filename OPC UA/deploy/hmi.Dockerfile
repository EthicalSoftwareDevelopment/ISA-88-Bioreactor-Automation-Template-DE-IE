# HMI image (Blazor Server, stateless — live state from Redis, history from QuestDB)
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY ["src/Bioreactor.Core/Bioreactor.Core.csproj", "src/Bioreactor.Core/"]
COPY ["src/Bioreactor.Hmi/Bioreactor.Hmi.csproj", "src/Bioreactor.Hmi/"]
RUN dotnet restore "src/Bioreactor.Hmi/Bioreactor.Hmi.csproj"
COPY src/ src/
RUN dotnet publish "src/Bioreactor.Hmi/Bioreactor.Hmi.csproj" -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "Bioreactor.Hmi.dll"]
