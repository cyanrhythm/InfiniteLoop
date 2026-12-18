import { computed, onBeforeUnmount, onMounted, ref } from 'vue';

export function useViewport() {
  const width = ref(typeof window === 'undefined' ? 1440 : window.innerWidth);

  const update = () => {
    width.value = window.innerWidth;
  };

  onMounted(() => {
    update();
    window.addEventListener('resize', update, { passive: true });
  });

  onBeforeUnmount(() => {
    window.removeEventListener('resize', update);
  });

  const isMobile = computed(() => width.value < 900);
  const isCompact = computed(() => width.value < 1200);

  return { width, isMobile, isCompact };
}
