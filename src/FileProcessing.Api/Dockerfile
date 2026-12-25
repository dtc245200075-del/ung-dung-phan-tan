FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["src/FileProcessing.Api/FileProcessing.Api.csproj", "src/FileProcessing.Api/"]
COPY ["src/FileProcessing.Contracts/FileProcessing.Contracts.csproj", "src/FileProcessing.Contracts/"]
RUN dotnet restore "src/FileProcessing.Api/FileProcessing.Api.csproj"

COPY ["src/FileProcessing.Contracts/", "src/FileProcessing.Contracts/"]
COPY ["src/FileProcessing.Api/", "src/FileProcessing.Api/"]
RUN dotnet publish "src/FileProcessing.Api/FileProcessing.Api.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

EXPOSE 5000
EXPOSE 5001

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "FileProcessing.Api.dll"]
