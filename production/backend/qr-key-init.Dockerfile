FROM alpine:3.24.4

ARG GIT_SHA=local
LABEL org.opencontainers.image.revision=$GIT_SHA
ENV GIT_SHA=$GIT_SHA

# Refresh inherited packages as well as OpenSSL so the init image includes musl
# security fixes released after the base image was published.
RUN apk upgrade --no-cache && apk add --no-cache openssl

ENTRYPOINT ["/bin/sh", "-ec", "if [ ! -s /keys/ticketing_qr_private_key ]; then umask 077; openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 -out /keys/ticketing_qr_private_key; chown 1654:1654 /keys/ticketing_qr_private_key; fi"]
