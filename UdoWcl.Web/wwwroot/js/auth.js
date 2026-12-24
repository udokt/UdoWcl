window.udowclAuth = {
    getToken: () => localStorage.getItem('udowcl_token'),
    getRefreshToken: () => localStorage.getItem('udowcl_refresh_token'),
    setToken: (token) => localStorage.setItem('udowcl_token', token),
    setRefreshToken: (refresh) => {
        if (refresh == null) localStorage.removeItem('udowcl_refresh_token');
        else localStorage.setItem('udowcl_refresh_token', refresh);
    },
    setTokens: (token, refresh) => {
        if (token == null) localStorage.removeItem('udowcl_token'); else localStorage.setItem('udowcl_token', token);
        if (refresh == null) localStorage.removeItem('udowcl_refresh_token'); else localStorage.setItem('udowcl_refresh_token', refresh);
    },
    removeToken: () => localStorage.removeItem('udowcl_token'),
    removeTokens: () => { localStorage.removeItem('udowcl_token'); localStorage.removeItem('udowcl_refresh_token'); }
};

window.udowclUtils = {
    downloadCsv: (filename, csvContent) => {
        // BOM + UTF-8 so Excel recognises Greek/special characters
        const bom = '\uFEFF';
        const blob = new Blob([bom + csvContent], { type: 'text/csv;charset=utf-8;' });
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = filename;
        document.body.appendChild(a);
        a.click();
        document.body.removeChild(a);
        URL.revokeObjectURL(url);
    }
};

