FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["src/FileProcessing.Worker/FileProcessing.Worker.csproj", "src/FileProcessing.Worker/"]
COPY ["src/FileProcessing.Contracts/FileProcessing.Contracts.csproj", "src/FileProcessing.Contracts/"]
RUN dotnet restore "src/FileProcessing.Worker/FileProcessing.Worker.csproj"

COPY ["src/FileProcessing.Contracts/", "src/FileProcessing.Contracts/"]
COPY ["src/FileProcessing.Worker/", "src/FileProcessing.Worker/"]
COPY ["src/FileProcessing.Api/Protos/jobstatus.proto", "src/FileProcessing.Api/Protos/jobstatus.proto"]
RUN dotnet publish "src/FileProcessing.Worker/FileProcessing.Worker.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS final
WORKDIR /app

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "FileProcessing.Worker.dll"]
