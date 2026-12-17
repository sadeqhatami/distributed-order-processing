FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY src/Orders/Orders.csproj src/Orders/
RUN dotnet restore src/Orders/Orders.csproj
COPY src/Orders/ src/Orders/
RUN dotnet publish src/Orders/Orders.csproj -c Release --no-restore -o /out
FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /out .
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet","Orders.dll"]
