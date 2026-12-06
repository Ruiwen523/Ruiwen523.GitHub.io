FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY SqlServerMultiAp.csproj ./
RUN dotnet restore SqlServerMultiAp.csproj
COPY Program.cs LoginDatabase.cs SqlServerTicketStore.cs ./
RUN dotnet publish SqlServerMultiAp.csproj -c Release --no-restore -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish ./
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "SqlServerMultiAp.dll"]
