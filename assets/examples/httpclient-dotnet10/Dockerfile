FROM mcr.microsoft.com/dotnet/sdk:10.0 AS order-build
WORKDIR /src
COPY OrderApi/OrderApi.csproj ./
RUN dotnet restore OrderApi.csproj
COPY OrderApi/Program.cs OrderApi/InventoryClient.cs ./
RUN dotnet publish OrderApi.csproj -c Release --no-restore -o /publish

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS inventory-build
WORKDIR /src
COPY InventoryApi/InventoryApi.csproj ./
RUN dotnet restore InventoryApi.csproj
COPY InventoryApi/Program.cs ./
RUN dotnet publish InventoryApi.csproj -c Release --no-restore -o /publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS app-base
WORKDIR /app
USER $APP_UID
EXPOSE 8080

FROM app-base AS order-api
COPY --from=order-build /publish ./
ENTRYPOINT ["dotnet", "OrderApi.dll"]

FROM app-base AS inventory-api
COPY --from=inventory-build /publish ./
ENTRYPOINT ["dotnet", "InventoryApi.dll"]
