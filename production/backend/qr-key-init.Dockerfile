FROM alpine:3.20

ARG GIT_SHA=local
LABEL org.opencontainers.image.revision=$GIT_SHA
ENV GIT_SHA=$GIT_SHA

RUN apk add --no-cache openssl

ENTRYPOINT ["/bin/sh", "-ec", "if [ ! -s /keys/ticketing_qr_private_key ]; then umask 077; openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 -out /keys/ticketing_qr_private_key; chown 1654:1654 /keys/ticketing_qr_private_key; fi"]
