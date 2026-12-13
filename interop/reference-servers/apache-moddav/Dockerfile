# Apache httpd with mod_dav and mod_dav_fs: the WebDAV reference that passes
# litmus in full (PLAN.md §3.7). Same idea as litmus' own tests/Containerfile,
# on the official Debian-based httpd image.
FROM httpd:2.4

RUN mkdir -p /usr/local/apache2/dav /usr/local/apache2/var \
 && chown -R www-data:www-data /usr/local/apache2/dav /usr/local/apache2/var \
 && sed -i \
        -e 's|^#LoadModule dav_module |LoadModule dav_module |' \
        -e 's|^#LoadModule dav_fs_module |LoadModule dav_fs_module |' \
        -e 's|^#LoadModule dav_lock_module |LoadModule dav_lock_module |' \
        /usr/local/apache2/conf/httpd.conf \
 && echo 'Include conf/extra/dav-reference.conf' >> /usr/local/apache2/conf/httpd.conf

COPY dav-reference.conf /usr/local/apache2/conf/extra/dav-reference.conf
