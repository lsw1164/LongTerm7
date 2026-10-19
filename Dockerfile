# LongTerm7: ASP.NET Core 서버 + Blazor WebAssembly 클라이언트를 이미지 하나로 만든다.
# 빌드: docker build --platform linux/amd64 -t longterm7 .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY LongTerm7.slnx ./
COPY src/LongTerm7.Domain/LongTerm7.Domain.csproj src/LongTerm7.Domain/
COPY src/LongTerm7.Shared/LongTerm7.Shared.csproj src/LongTerm7.Shared/
COPY src/LongTerm7.Client/LongTerm7.Client.csproj src/LongTerm7.Client/
COPY src/LongTerm7.Server/LongTerm7.Server.csproj src/LongTerm7.Server/
RUN dotnet restore src/LongTerm7.Server/LongTerm7.Server.csproj
COPY src/ src/
RUN dotnet publish src/LongTerm7.Server/LongTerm7.Server.csproj -c Release -o /app --no-restore

# Debian 기반 이미지: tzdata(Asia/Seoul)와 ICU가 들어 있다.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ConnectionStrings__Default="Data Source=/data/longterm7.db"
RUN mkdir -p /data && chown app:app /data
VOLUME /data
COPY --from=build /app .
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "LongTerm7.Server.dll"]
