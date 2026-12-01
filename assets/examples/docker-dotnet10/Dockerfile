FROM mcr.microsoft.com/dotnet/sdk:10.0-noble AS build
WORKDIR /src
COPY global.json Directory.Build.props DockerTodo.slnx ./
COPY src/TodoData/TodoData.csproj src/TodoData/
COPY src/TodoApi/TodoApi.csproj src/TodoApi/
COPY src/TodoMigrator/TodoMigrator.csproj src/TodoMigrator/
RUN dotnet restore DockerTodo.slnx
COPY src/ src/
RUN dotnet publish src/TodoApi/TodoApi.csproj -c Release --no-restore -o /publish/api /p:UseAppHost=false \
 && dotnet publish src/TodoMigrator/TodoMigrator.csproj -c Release --no-restore -o /publish/migrator /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble AS final
WORKDIR /app
COPY --from=build /publish/api/ ./
COPY --from=build /publish/migrator/ ./migrator/
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER app
ENTRYPOINT ["dotnet", "TodoApi.dll"]
