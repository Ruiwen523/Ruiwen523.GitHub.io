FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY RedisMultiAp.csproj ./
RUN dotnet restore RedisMultiAp.csproj
COPY Program.cs RedisTicketStore.cs ./
RUN dotnet publish RedisMultiAp.csproj -c Release --no-restore -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish ./
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "RedisMultiAp.dll"]
