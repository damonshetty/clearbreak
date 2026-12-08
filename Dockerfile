FROM node:22-bookworm AS ui
WORKDIR /src/web/clearbreak-ui
COPY web/clearbreak-ui/package.json web/clearbreak-ui/package-lock.json ./
RUN npm ci
COPY web/clearbreak-ui/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/ClearBreak.Api/ClearBreak.Api.csproj -c Release -o /out

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /out .
COPY --from=ui /src/web/clearbreak-ui/dist/clearbreak-ui/browser ./wwwroot
COPY eval/results/latest.json ./eval-summary.json
ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production
ENV Investigator__Provider=Extractive
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=5 \
  CMD curl -fsS http://localhost:8080/api/health || exit 1
ENTRYPOINT ["dotnet", "ClearBreak.Api.dll"]
