import axios from 'axios';

const apiClient = axios.create({
  baseURL: import.meta.env.VITE_API_BASE_URL,
});

// Add request interceptors here (e.g. auth headers, request logging)
apiClient.interceptors.request.use((config) => {
  return config;
});

// Add response interceptors here (e.g. error normalisation, token refresh)
apiClient.interceptors.response.use(
  (response) => response,
  (error) => Promise.reject(error),
);

export default apiClient;
