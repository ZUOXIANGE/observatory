FROM node:24-alpine AS web
WORKDIR /src
COPY src/ObservePlatform.Web/package.json src/ObservePlatform.Web/package-lock.json ./
RUN npm ci
COPY src/ObservePlatform.Web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props ObservePlatform.slnx ./
COPY src/ObservePlatform.Api/ src/ObservePlatform.Api/
RUN dotnet publish src/ObservePlatform.Api/ObservePlatform.Api.csproj \
    -c Release \
    -o /app/publish \
    /p:UseAppHost=false
COPY --from=web /src/dist /app/publish/wwwroot

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://0.0.0.0:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "ObservePlatform.Api.dll"]

