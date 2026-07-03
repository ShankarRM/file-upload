FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS base
WORKDIR /app

FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY ["CompressionWorker/CompressionWorker.csproj", "CompressionWorker/"]
RUN dotnet restore "CompressionWorker/CompressionWorker.csproj"
COPY CompressionWorker/ CompressionWorker/
WORKDIR "/src/CompressionWorker"
RUN dotnet publish -c Release -o /app/publish

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "CompressionWorker.dll"]
