FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ProductApi/ProductApi.csproj ProductApi/
RUN dotnet restore ProductApi/ProductApi.csproj
COPY ProductApi/ ProductApi/
RUN dotnet publish ProductApi/ProductApi.csproj -c Release --no-restore -o /publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /publish/ ./
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "ProductApi.dll"]
