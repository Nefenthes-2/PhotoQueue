export default {
  server: {
    host: "127.0.0.1",
    proxy: {"/api": {target:"http://127.0.0.1:5184", changeOrigin:true}}
  }
}
