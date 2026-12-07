# Image of the one deployable. Replaced by `dotnet publish /t:PublishContainer` in T12.
#   docker build -t coffee-shop/host .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/Host/CoffeeShop.Host/CoffeeShop.Host.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "CoffeeShop.Host.dll"]
