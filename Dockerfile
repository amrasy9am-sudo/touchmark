FROM mcr.microsoft.com/dotnet/sdk:10.0-noble AS build
WORKDIR /code
COPY global.json Directory.Build.props ./
COPY src/Touchmark.Domain/*.csproj src/Touchmark.Domain/
COPY src/Touchmark.Api/*.csproj src/Touchmark.Api/
RUN dotnet restore src/Touchmark.Api
COPY src src
RUN dotnet publish src/Touchmark.Api -c Release --no-restore -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble
# The page tools: poppler reads PDF files, ImageMagick straightens scans, Tesseract reads them, util-linux limits all three.
RUN apt-get update && apt-get install -y --no-install-recommends poppler-utils imagemagick tesseract-ocr util-linux fontconfig fonts-liberation \
  && rm -rf /var/lib/apt/lists/*
COPY deploy/imagemagick-policy.xml /etc/ImageMagick-6/policy.xml
WORKDIR /app
COPY --from=build /out .
ENV DOTNET_gcServer=0 DOTNET_GCConserveMemory=7 OMP_THREAD_LIMIT=1 PORT=8080 ASPNETCORE_ENVIRONMENT=Production
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "Touchmark.Api.dll"]
