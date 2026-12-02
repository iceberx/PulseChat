FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["PulseChat.slnx", "./"]
COPY ["src/PulseChat.Api/PulseChat.Api.csproj", "src/PulseChat.Api/"]
COPY ["tests/PulseChat.Tests/PulseChat.Tests.csproj", "tests/PulseChat.Tests/"]
RUN dotnet restore "src/PulseChat.Api/PulseChat.Api.csproj"

COPY . .
RUN dotnet publish "src/PulseChat.Api/PulseChat.Api.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
EXPOSE 8080

ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "PulseChat.Api.dll"]