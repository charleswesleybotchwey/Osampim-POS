# Build the web app, then the API, and serve the web build from the API's wwwroot.
FROM node:22-alpine AS web
WORKDIR /web
COPY apps/web/package*.json ./
RUN npm ci
COPY apps/web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props Osampim.sln ./
COPY src/ src/
COPY tests/ tests/
RUN dotnet restore src/Osampim.Api/Osampim.Api.csproj
RUN dotnet publish src/Osampim.Api/Osampim.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
RUN apt-get update && apt-get install -y --no-install-recommends postgresql-client && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app ./
COPY --from=web /web/dist ./wwwroot
EXPOSE 5000
ENTRYPOINT ["dotnet", "Osampim.Api.dll"]
