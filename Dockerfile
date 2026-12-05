# One Dockerfile for every service, e.g.
#   docker build --build-arg PROJECT=src/Services/Ordering/CoffeeShop.Ordering.Api/CoffeeShop.Ordering.Api.csproj -t coffee-shop/ordering .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG PROJECT
WORKDIR /src
COPY . .
RUN dotnet publish "$PROJECT" -c Release -o /app \
 && basename "$PROJECT" .csproj > /app/entrypoint-name

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["sh", "-c", "exec dotnet \"$(cat entrypoint-name).dll\""]
