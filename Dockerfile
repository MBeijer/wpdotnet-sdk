FROM packages.home.eevul.net/nginx-php8:latest AS composer
USER root
WORKDIR /build
ENV COMPOSER_ALLOW_SUPERUSER=1
COPY composer.json composer.lock ./
RUN composer install --no-autoloader --ignore-platform-req=php --no-interaction --prefer-dist --no-progress \
    && test -f wordpress/wp-includes/version.php

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
ARG BUILD_CONFIGURATION=Release
ARG VER=/p:Version=7.2.0-dev
ARG PEACHPIE_VERSION=1.2.0-dev
WORKDIR /src
COPY . .
COPY --from=composer /build/wordpress/ wordpress/
RUN test "$BUILD_CONFIGURATION" = Release && mkdir -p peachpie/.nugs && \
    BUILD_ONLY=1 bash ci/packages.sh "${VER#/p:Version=}" "$PEACHPIE_VERSION"
