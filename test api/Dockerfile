# 1. Build Stage
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
# Force the published assembly name to 'app.dll'
RUN dotnet publish "test api.csproj" -c Release -o /app /p:AssemblyName=app

# 2. Runtime Stage
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
EXPOSE 8001
ENV ASPNETCORE_URLS=http://+:8001
ENTRYPOINT ["dotnet", "app.dll"]