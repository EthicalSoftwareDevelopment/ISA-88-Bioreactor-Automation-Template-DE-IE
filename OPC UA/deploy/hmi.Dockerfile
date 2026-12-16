# HMI image (Blazor Server, stateless — live state from Redis, history from QuestDB)
# Build context = repository root.
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY ["Bioreactor.Core/Bioreactor.Core.csproj", "Bioreactor.Core/"]
COPY ["HMI/Bioreactor.Hmi/Bioreactor.Hmi.csproj", "HMI/Bioreactor.Hmi/"]
RUN dotnet restore "HMI/Bioreactor.Hmi/Bioreactor.Hmi.csproj"
COPY Bioreactor.Core/ Bioreactor.Core/
COPY HMI/ HMI/
RUN dotnet publish "HMI/Bioreactor.Hmi/Bioreactor.Hmi.csproj" -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS runtime
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "Bioreactor.Hmi.dll"]

