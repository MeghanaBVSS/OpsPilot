import { Component, ElementRef, viewChild, input, effect, inject, OnDestroy } from '@angular/core';
import { use, init, EChartsType } from 'echarts/core';
import { LineChart, BarChart } from 'echarts/charts';
import { GridComponent, TooltipComponent, AriaComponent } from 'echarts/components';
import { CanvasRenderer } from 'echarts/renderers';
import { Theme } from '../core/theme';
use([LineChart, BarChart, GridComponent, TooltipComponent, AriaComponent, CanvasRenderer]);
@Component({
  selector: 'op-chart',
  template: `
    <div #canvas class="chart" role="img" [attr.aria-label]="label()"></div>
  `,
})
export class Chart implements OnDestroy {
  label = input.required<string>();
  labels = input.required<string[]>();
  values = input.required<(number | null)[]>();
  color = input('#9279ff');
  bar = input(false);
  unit = input('');
  private canvas = viewChild.required<ElementRef<HTMLElement>>('canvas');
  private chart?: EChartsType;
  private resize?: ResizeObserver;
  theme = inject(Theme);
  constructor() {
    effect(() => {
      const el = this.canvas().nativeElement,
        light = this.theme.light(),
        color = this.color();
      if (!this.chart) {
        this.chart = init(el);
        this.resize = new ResizeObserver(() => this.chart?.resize());
        this.resize.observe(el);
      }
      const axisLabel = {
        color: light ? '#616678' : '#989cae',
        fontSize: 10,
        fontFamily: 'Inter Variable',
        hideOverlap: true,
      };
      this.chart.setOption(
        {
          animationDuration: 260,
          aria: { enabled: true },
          tooltip: { trigger: 'axis', renderMode: 'richText', confine: true },
          grid: { left: 10, right: 12, bottom: 10, top: 14, containLabel: true },
          xAxis: {
            type: 'category',
            data: this.labels(),
            axisLine: { show: false },
            axisTick: { show: false },
            axisLabel,
            boundaryGap: this.bar(),
          },
          yAxis: {
            type: 'value',
            minInterval: this.unit() ? 0 : 1,
            splitNumber: 3,
            axisLabel: { ...axisLabel, formatter: '{value}' + this.unit() },
            splitLine: { lineStyle: { color: light ? '#e4e6ee' : '#2d303c', type: 'dashed' } },
          },
          series: [
            {
              type: this.bar() ? 'bar' : 'line',
              name: this.label(),
              data: this.values(),
              symbol: 'circle',
              symbolSize: 5,
              showSymbol: this.values().filter((v) => v != null).length < 8,
              smooth: 0.18,
              barMaxWidth: 18,
              lineStyle: { width: 2 },
              itemStyle: { color, borderRadius: [3, 3, 0, 0] },
              areaStyle: { opacity: 0.09 },
            },
          ],
        },
        true,
      );
    });
  }
  ngOnDestroy() {
    this.resize?.disconnect();
    this.chart?.dispose();
  }
}
