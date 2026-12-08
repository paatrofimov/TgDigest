# The bot (webhook) for Google Cloud Run. The digest itself runs in GitHub Actions, not here.
# Cloud Run sets $PORT; the default role is webhook.
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /repo
COPY . .
RUN dotnet publish src/TgDigest.Bot -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:9.0
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "TgDigest.Bot.dll"]
CMD ["--role", "webhook"]
